using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GarmentManager.Data;
using GarmentManager.Security;
using GarmentManager.Sync;

namespace GarmentManager.Inventory
{
    internal sealed class ProductService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal ProductService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        internal IList<InventoryItem> CreateProduct(string adminToken, ProductDraft product, IList<VariantDraft> variants, bool checkExisting = false)
        {
            var actor = RequireAdmin(adminToken);
            ValidateProduct(product, variants);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    if (checkExisting)
                    {
                        using (var check = connection.CreateCommand())
                        {
                            check.Transaction = transaction;
                            check.CommandText = @"SELECT v.size,v.colour FROM product_variants v JOIN products p ON v.product_id=p.id
WHERE p.is_archived=0 AND p.name=@name COLLATE NOCASE";
                            check.Parameters.AddWithValue("@name", product.Name.Trim());

                            using (var reader = check.ExecuteReader())
                                while (reader.Read())
                                    foreach (var variant in variants)
                                        if (String.Equals(variant.Size, reader.GetString(0), StringComparison.OrdinalIgnoreCase) && String.Equals(variant.Colour, reader.GetString(1), StringComparison.OrdinalIgnoreCase))
                                            throw new InvalidOperationException("Size " + variant.Size + " already exists in this colour. Use Receive stock for that size or give the new item a different name.");
                        }
                    }
                    var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    var created = CreateProductWithinTransaction(connection, transaction, actor, product, variants, now);
                    transaction.Commit();
                    return created;
                }
            }
        }

        private static IList<InventoryItem> CreateProductWithinTransaction(SQLiteConnection connection, SQLiteTransaction transaction, AuthSession actor, ProductDraft product, IList<VariantDraft> variants, string now)
        {
            long productId;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO products(name, description, category, low_stock_threshold, created_utc, updated_utc)
VALUES (@name, @description, @category, @threshold, @created, @updated)";
                command.Parameters.AddWithValue("@name", product.Name.Trim());
                command.Parameters.AddWithValue("@description", (product.Description ?? String.Empty).Trim());
                command.Parameters.AddWithValue("@category", product.Category.Trim());
                command.Parameters.AddWithValue("@threshold", product.LowStockThreshold);
                command.Parameters.AddWithValue("@created", now);
                command.Parameters.AddWithValue("@updated", now);
                command.ExecuteNonQuery();
            }
            productId = LastInsertId(connection, transaction);
            var created = new List<InventoryItem>();
            foreach (var variant in variants)
            {
                var barcode = GenerateUniqueBarcode(connection, transaction);
                var costMinor = MoneyToMinor(variant.CostPrice);
                var sellingMinor = MoneyToMinor(variant.SellingPrice);
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"INSERT INTO product_variants(product_id, size, colour, barcode, cost_price_minor, selling_price_minor, on_hand, created_utc, updated_utc)
VALUES (@productId, @size, @colour, @barcode, @cost, @selling, @quantity, @created, @updated)";
                    command.Parameters.AddWithValue("@productId", productId);
                    command.Parameters.AddWithValue("@size", variant.Size.Trim());
                    command.Parameters.AddWithValue("@colour", variant.Colour.Trim());
                    command.Parameters.AddWithValue("@barcode", barcode);
                    command.Parameters.AddWithValue("@cost", (object)costMinor ?? DBNull.Value);
                    command.Parameters.AddWithValue("@selling", sellingMinor);
                    command.Parameters.AddWithValue("@quantity", variant.InitialQuantity);
                    command.Parameters.AddWithValue("@created", now);
                    command.Parameters.AddWithValue("@updated", now);
                    command.ExecuteNonQuery();
                }
                var variantId = LastInsertId(connection, transaction);
                if (variant.InitialQuantity > 0)
                    InsertMovement(connection, transaction, variantId, "opening", variant.InitialQuantity, variant.CostPrice, "Opening stock", actor.UserId, now);
                created.Add(new InventoryItem { ProductId = productId, VariantId = variantId, Name = product.Name.Trim(), Description = (product.Description ?? String.Empty).Trim(), Category = product.Category.Trim(), Size = variant.Size.Trim(), Colour = variant.Colour.Trim(), Barcode = barcode, CostPrice = variant.CostPrice, SellingPrice = variant.SellingPrice, Quantity = variant.InitialQuantity, Received = variant.InitialQuantity, LowStockThreshold = product.LowStockThreshold });
            }
            foreach (var item in created)
                OutboxService.AddProductSnapshot(connection, transaction, item, now, false);
            AuditWriter.Write(connection, transaction, actor.UserId, "product_created", "product", productId.ToString(CultureInfo.InvariantCulture), "{}");
            return created;
        }

        internal InventoryItem FindByBarcode(string sessionToken, string barcode)
        {
            var actor = RequireSession(sessionToken);
            var cleanBarcode = (barcode ?? String.Empty).Trim();
            if (cleanBarcode.Length == 0 || cleanBarcode.Length > 64)
                return null;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = SelectInventory + " WHERE v.barcode = @barcode AND p.is_archived = 0";
                    command.Parameters.AddWithValue("@barcode", cleanBarcode);
                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read())
                            return null;
                        var item = ReadItem(reader);
                        if (actor.Role != UserRole.Admin)
                            item.CostPrice = null;
                        return item;
                    }
                }
            }
        }

        internal IList<InventoryItem> AssistantItems(string token, string name)
        {
            RequireAdmin(token);
            using(var db=DatabaseInitializer.CreateConnection(_databasePath))
            using(var cmd=db.CreateCommand())
            {
                db.Open();
                cmd.CommandText=SelectInventory+" WHERE p.is_archived=0 AND lower(replace(p.name,'-',' '))=lower(@name) ORDER BY p.id DESC";
                cmd.Parameters.AddWithValue("@name",name);
                var items=new List<InventoryItem>();
                using(var reader=cmd.ExecuteReader()) while(reader.Read()) items.Add(ReadItem(reader));
                return items;
            }
        }

        internal IList<InventoryItem> PreviousItems(string token, string prefix, long productId)
        {
            RequireAdmin(token);
            var result = new List<InventoryItem>();
            using (var db = DatabaseInitializer.CreateConnection(_databasePath))
            using (var cmd = db.CreateCommand())
            {
                db.Open();
                cmd.CommandText = SelectInventory + (productId == 0
                    ? @" WHERE p.is_archived=0 AND instr(lower(p.name),lower(@term))=1 AND v.id=(SELECT min(x.id) FROM product_variants x WHERE x.product_id=p.id) ORDER BY p.id DESC LIMIT 6"
                    : " WHERE p.is_archived=0 AND p.id=@id ORDER BY v.id");
                if (productId == 0) cmd.Parameters.AddWithValue("@term", prefix.Trim());
                else cmd.Parameters.AddWithValue("@id", productId);
                using (var reader = cmd.ExecuteReader()) while (reader.Read()) result.Add(ReadItem(reader));
            }
            return result;
        }

        internal InventoryPage Search(string adminToken, string searchText, int page, int pageSize, bool includeArchived, int stockFilter = 0)
        {
            RequireAdmin(adminToken);
            ValidatePage(page, pageSize);

            var term = (searchText ?? String.Empty).Trim();
            var pattern = "%" + term + "%";
            var items = new List<InventoryItem>();
            long total;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT COUNT(*) FROM product_variants v JOIN products p ON p.id = v.product_id
WHERE (@includeArchived = 1 OR p.is_archived = 0)
AND (@sf=0 OR (@sf=1 AND v.on_hand>0) OR (@sf=2 AND v.on_hand<=p.low_stock_threshold) OR (@sf=3 AND v.on_hand=0))
AND (@term = '' OR p.name LIKE @pattern OR p.description LIKE @pattern OR p.category LIKE @pattern OR v.size LIKE @pattern OR v.colour LIKE @pattern OR v.barcode LIKE @pattern)";
                    command.Parameters.AddWithValue("@sf",stockFilter);
                    command.Parameters.AddWithValue("@includeArchived", includeArchived ? 1 : 0);
                    command.Parameters.AddWithValue("@term", term);
                    command.Parameters.AddWithValue("@pattern", pattern);
                    total = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                using (var command = connection.CreateCommand())
                {
                    command.CommandText = SelectInventory + @" WHERE (@includeArchived = 1 OR p.is_archived = 0)
AND (@sf=0 OR (@sf=1 AND v.on_hand>0) OR (@sf=2 AND v.on_hand<=p.low_stock_threshold) OR (@sf=3 AND v.on_hand=0))
AND (@term = '' OR p.name LIKE @pattern OR p.description LIKE @pattern OR p.category LIKE @pattern OR v.size LIKE @pattern OR v.colour LIKE @pattern OR v.barcode LIKE @pattern)
ORDER BY p.id DESC, v.size COLLATE NOCASE, v.colour COLLATE NOCASE
LIMIT @limit OFFSET @offset";
                    command.Parameters.AddWithValue("@sf",stockFilter);
                    command.Parameters.AddWithValue("@includeArchived", includeArchived ? 1 : 0);
                    command.Parameters.AddWithValue("@term", term);
                    command.Parameters.AddWithValue("@pattern", pattern);
                    command.Parameters.AddWithValue("@limit", pageSize);
                    command.Parameters.AddWithValue("@offset", ((long)page - 1L) * pageSize);
                    using (var reader = command.ExecuteReader())
                        while (reader.Read())
                            items.Add(ReadItem(reader));
                }
            }

            return new InventoryPage { Items = items, Page = page, PageSize = pageSize, TotalItems = total };
        }

        internal InventoryPage GetLowStock(string adminToken, int page, int pageSize)
        {
            RequireAdmin(adminToken);
            ValidatePage(page, pageSize);
            var items = new List<InventoryItem>();
            long total;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT COUNT(*) FROM product_variants v JOIN products p ON p.id = v.product_id WHERE p.is_archived = 0 AND v.on_hand <= p.low_stock_threshold";
                    total = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = SelectInventory + " WHERE p.is_archived = 0 AND v.on_hand <= p.low_stock_threshold ORDER BY v.on_hand, p.name COLLATE NOCASE LIMIT @limit OFFSET @offset";
                    command.Parameters.AddWithValue("@limit", pageSize);
                    command.Parameters.AddWithValue("@offset", ((long)page - 1L) * pageSize);
                    using (var reader = command.ExecuteReader())
                        while (reader.Read())
                            items.Add(ReadItem(reader));
                }
            }
            return new InventoryPage { Items = items, Page = page, PageSize = pageSize, TotalItems = total };
        }

        internal int AdjustStock(string adminToken, string barcode, int quantityDelta, string reason, decimal? unitCost)
        {
            var actor = RequireAdmin(adminToken);
            if (quantityDelta == 0 || Math.Abs((long)quantityDelta) > 1000000)
                throw new ArgumentOutOfRangeException("quantityDelta", "Stock adjustment must be between 1 and 1,000,000 units in either direction.");
            if (String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 200 || reason.Trim().StartsWith("Receipt correction #",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A reason of 1 to 200 characters is required.", "reason");
            var costMinor = MoneyToMinor(unitCost);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    var balance = ApplyStock(connection, transaction, actor, barcode, quantityDelta, reason, costMinor);
                    transaction.Commit();
                    return balance;
                }
            }
        }

        private static int ApplyStock(SQLiteConnection connection, SQLiteTransaction transaction, AuthSession actor, string barcode, int quantityDelta, string reason, long? costMinor)
        {
            long variantId;
            int currentQuantity;
            long? currentCost;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"SELECT v.id, v.on_hand, v.cost_price_minor
FROM product_variants v JOIN products p ON p.id = v.product_id WHERE v.barcode = @barcode COLLATE NOCASE AND p.is_archived = 0";
                command.Parameters.AddWithValue("@barcode", (barcode ?? String.Empty).Trim());
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                        throw new InvalidOperationException("No product variant matches that barcode.");
                    variantId = reader.GetInt64(0);
                    currentQuantity = reader.GetInt32(1);
                    currentCost = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2);
                }
            }

            var newQuantityLong = (long)currentQuantity + quantityDelta;
            if (newQuantityLong < 0 || newQuantityLong > Int32.MaxValue)
                throw new InvalidOperationException("The adjustment would create an invalid stock balance.");
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE product_variants SET on_hand = @quantity, cost_price_minor = @cost, updated_utc = @updated WHERE id = @id";
                command.Parameters.AddWithValue("@quantity", (int)newQuantityLong);
                command.Parameters.AddWithValue("@cost", (object)costMinor ?? (object)currentCost ?? DBNull.Value);
                command.Parameters.AddWithValue("@updated", now);
                command.Parameters.AddWithValue("@id", variantId);
                command.ExecuteNonQuery();
            }

            var snapshotMinor = costMinor ?? currentCost;
            InsertMovementMinor(connection, transaction, variantId, "adjustment", quantityDelta, snapshotMinor, reason.Trim(), actor.UserId, now);
            var updatedItem = ReadVariantSnapshot(connection, transaction, variantId);
            OutboxService.AddStockAdjustmentEvent(connection, transaction, updatedItem, quantityDelta, reason.Trim(), now);
            OutboxService.AddProductSnapshot(connection, transaction, updatedItem, now, false);
            AuditWriter.Write(connection, transaction, actor.UserId, "stock_adjusted", "product_variant", variantId.ToString(CultureInfo.InvariantCulture), "{}");
            return (int)newQuantityLong;
        }

        private const string PositiveAddition = @"m.movement_type IN ('opening','receipt','adjustment')
AND m.quantity_delta>0 AND m.reason NOT LIKE 'Receipt correction #%'";
        private const string ReceiptCount = @"m.quantity_delta + COALESCE((SELECT SUM(c.quantity_delta)
FROM stock_movements c WHERE c.variant_id=m.variant_id AND c.movement_type='adjustment'
AND c.reason='Receipt correction #' || m.id AND c.id>m.id),0)";

        internal InventoryPage Additions(string token, string search, int page, int limit)
        {
            RequireAdmin(token);
            if(page<1 || limit<1 || limit>200) throw new ArgumentOutOfRangeException("page");
            const string from=@" FROM stock_movements m JOIN product_variants v ON v.id=m.variant_id
JOIN products p ON p.id=v.product_id WHERE "+PositiveAddition+@"
AND (@q='' OR instr(lower(p.name || ' ' || v.barcode || ' ' || v.size || ' ' || v.colour || ' ' || m.reason),lower(@q))>0)";
            var items=new List<InventoryItem>();
            using(var db=DatabaseInitializer.CreateConnection(_databasePath))
            using(var cmd=db.CreateCommand()){
                db.Open();
                cmd.Parameters.AddWithValue("@q",(search??"").Trim());
                cmd.CommandText="SELECT COUNT(*)"+from;
                long total=Convert.ToInt64(cmd.ExecuteScalar());
                cmd.Parameters.AddWithValue("@limit",limit);
                cmd.Parameters.AddWithValue("@offset",checked((page-1)*limit));
                cmd.CommandText=InventoryFields+ReceiptCount+",m.id,m.created_utc,m.reason,m.quantity_delta,m.unit_cost_minor"+from+" ORDER BY m.id DESC LIMIT @limit OFFSET @offset";
                using(var reader=cmd.ExecuteReader()) while(reader.Read()){
                    var row=ReadItem(reader);
                    row.MovementId=reader.GetInt64(14);
                    row.AddedAt=DateTime.Parse(reader.GetString(15),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind).ToLocalTime().ToString("dd MMM yy HH:mm");
                    row.Source=reader.GetString(16);
                    if(row.Source.StartsWith("Invoice Stock ",StringComparison.Ordinal)) row.Source="Stock received";
                    row.OriginalReceived=reader.GetInt32(17);
                    row.OriginalCost=reader.IsDBNull(18)?(decimal?)null:MinorToMoney(reader.GetInt64(18));
                    items.Add(row);
                }
                return new InventoryPage{Page=page,PageSize=limit,TotalItems=total,Items=items};
            }
        }

        // Keep the barcode and movements available to past bills and returns.
        internal void DeleteVariant(string token,InventoryItem original)
        {
            var actor=RequireAdmin(token);
            string now=DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);
            using(var db=DatabaseInitializer.CreateConnection(_databasePath)){
                db.Open();
                using(var tx=db.BeginTransaction(IsolationLevel.Serializable))
                using(var cmd=db.CreateCommand()){
                    cmd.Transaction=tx;
                    var current=ReadVariantSnapshot(db,tx,original.VariantId);
                    if(current.IsArchived || current.ProductId!=original.ProductId || current.Name!=original.Name ||
                       current.Size!=original.Size || current.Colour!=original.Colour || current.Quantity!=original.Quantity)
                        throw new InvalidOperationException("Item changed. Refresh before deleting.");
                    cmd.Parameters.AddWithValue("@id",current.VariantId);
                    cmd.Parameters.AddWithValue("@p",current.ProductId);
                    cmd.Parameters.AddWithValue("@now",now);
                    cmd.CommandText="SELECT COUNT(*) FROM product_variants WHERE product_id=@p";
                    if(Convert.ToInt32(cmd.ExecuteScalar())==1){
                        cmd.CommandText="UPDATE products SET is_archived=1,updated_utc=@now WHERE id=@p";
                        cmd.ExecuteNonQuery();
                    }else{
                        cmd.CommandText=@"INSERT INTO products(name,description,category,low_stock_threshold,is_archived,created_utc,updated_utc)
SELECT name,description,category,low_stock_threshold,1,created_utc,@now FROM products WHERE id=@p";
                        cmd.ExecuteNonQuery();
                        cmd.CommandText="UPDATE product_variants SET product_id=last_insert_rowid(),updated_utc=@now WHERE id=@id";
                        cmd.ExecuteNonQuery();
                    }
                    OutboxService.AddProductSnapshot(db,tx,ReadVariantSnapshot(db,tx,current.VariantId),now,true);
                    AuditWriter.Write(db,tx,actor.UserId,"variant_deleted","product_variant",current.VariantId.ToString(CultureInfo.InvariantCulture),"{}");
                    tx.Commit();
                }
            }
        }

        internal void EditItem(string token, InventoryItem original, string name, string size, string colour, decimal cost, decimal price, int? received=null)
        {
            var actor=RequireAdmin(token);
            if(cost<=0 || price<=0) throw new ArgumentException("Enter both prices above zero.");
            if(name=="") name="NA";
            if(size=="") size="NA";
            if(colour=="") colour="NA";
            ValidateProduct(new ProductDraft{Name=name,Category=original.Category,Description=original.Description},
                new List<VariantDraft>{new VariantDraft{Size=size,Colour=colour,CostPrice=cost,SellingPrice=price,InitialQuantity=1}});
            string now=DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);
            using(var db=DatabaseInitializer.CreateConnection(_databasePath)){
                db.Open();
                using(var tx=db.BeginTransaction(IsolationLevel.Serializable))
                using(var cmd=db.CreateCommand()){
                    cmd.Transaction=tx;
                    var snapshot=ReadVariantSnapshot(db,tx,original.VariantId);
                    if(snapshot.IsArchived || snapshot.Name!=original.Name || snapshot.Size!=original.Size || snapshot.Colour!=original.Colour ||
                       snapshot.CostPrice!=original.CostPrice || snapshot.SellingPrice!=original.SellingPrice)
                        throw new InvalidOperationException("Item changed. Refresh and try again.");
                    cmd.Parameters.AddWithValue("@id",original.VariantId);
                    cmd.Parameters.AddWithValue("@p",original.ProductId);
                    cmd.Parameters.AddWithValue("@name",name);
                    cmd.Parameters.AddWithValue("@size",size);
                    cmd.Parameters.AddWithValue("@colour",colour);
                    cmd.Parameters.AddWithValue("@cost",MoneyToMinor(cost));
                    cmd.Parameters.AddWithValue("@price",MoneyToMinor(price,true));
                    cmd.Parameters.AddWithValue("@now",now);
                    cmd.CommandText=@"SELECT COUNT(*) FROM products p JOIN product_variants v ON v.product_id=p.id
WHERE p.is_archived=0 AND v.id<>@id AND p.name=@name COLLATE NOCASE AND v.size=@size COLLATE NOCASE AND v.colour=@colour COLLATE NOCASE";
                    if(Convert.ToInt32(cmd.ExecuteScalar())>0)throw new ArgumentException("This item already exists.");
                    long product=original.ProductId;
                    if(name!=original.Name){
                        cmd.CommandText="SELECT COUNT(*) FROM product_variants WHERE product_id=@p";
                        if(Convert.ToInt32(cmd.ExecuteScalar())==1){
                            cmd.CommandText="UPDATE products SET name=@name, updated_utc=@now WHERE id=@p";
                            cmd.ExecuteNonQuery();
                        }else{
                            cmd.CommandText=@"INSERT INTO products(name,description,category,low_stock_threshold,created_utc,updated_utc)
SELECT @name,description,category,low_stock_threshold,@now,@now FROM products WHERE id=@p";
                            cmd.ExecuteNonQuery();
                            cmd.CommandText="SELECT last_insert_rowid()";
                            product=Convert.ToInt64(cmd.ExecuteScalar());
                        }
                    }
                    cmd.Parameters.AddWithValue("@newProduct",product);
                    cmd.CommandText=@"UPDATE product_variants SET product_id=@newProduct,size=@size,colour=@colour,
cost_price_minor=@cost,selling_price_minor=@price,updated_utc=@now WHERE id=@id";
                    cmd.ExecuteNonQuery();
                    if(received.HasValue && received.Value!=original.Received){
                        if(original.MovementId<=0 || received.Value<1 || received.Value>1000000)
                            throw new ArgumentException("Enter 1 to 1,000,000 pieces.");
                        cmd.Parameters.AddWithValue("@movement",original.MovementId);
                        cmd.CommandText="SELECT "+ReceiptCount+" FROM stock_movements m WHERE m.id=@movement AND m.variant_id=@id AND "+PositiveAddition;
                        if(Convert.ToInt32(cmd.ExecuteScalar())!=original.Received || snapshot.Quantity!=original.Quantity)
                            throw new InvalidOperationException("Stock changed. Refresh history before editing.");
                        ApplyStock(db,tx,actor,original.Barcode,received.Value-original.Received,
                            "Receipt correction #"+original.MovementId.ToString(CultureInfo.InvariantCulture),null);
                    } else
                        OutboxService.AddProductSnapshot(db,tx,ReadVariantSnapshot(db,tx,original.VariantId),now,false);
                    AuditWriter.Write(db,tx,actor.UserId,"item_edited","product_variant",original.VariantId.ToString(CultureInfo.InvariantCulture),"{}");
                    tx.Commit();
                }
            }
        }

        internal IList<InventoryItem> ImportInvoice(string token, string reference, IList<InvoiceLine> rows, ProductDraft stockDraft=null)
        {
            var actor = RequireAdmin(token);
            if (String.IsNullOrWhiteSpace(reference) || reference.Trim().Length > 120)
                throw new ArgumentException("Enter supplier and invoice number.");
            if (rows == null || rows.Count == 0 || rows.Count > 100)
                throw new ArgumentException("Review 1 to 100 items.");
            string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var saved = new List<InventoryItem>();
            using (var db = DatabaseInitializer.CreateConnection(_databasePath))
            {
                db.Open();
                using (var tx = db.BeginTransaction(IsolationLevel.Serializable))
                using (var cmd = db.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT OR IGNORE INTO app_settings(setting_key,setting_value) VALUES (@key,@stamp)";
                    cmd.Parameters.AddWithValue("@key", "invoice:" + reference.Trim().ToUpperInvariant());
                    cmd.Parameters.AddWithValue("@stamp", now);
                    if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("This supplier invoice is already saved.");
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var row in rows)
                    {
                        string name = (row.name ?? "").Trim(), size = (row.size ?? "").Trim(), colour = (row.colour ?? "").Trim();
                        if(size=="") size="NA";
                        if(colour=="") colour="NA";
                        if(name=="") name="NA";
                        if(String.IsNullOrWhiteSpace(row.quantity)) row.quantity="1";
                        int qty;
                        if (name == "" || size == "" || colour == "" || !Int32.TryParse(row.quantity, NumberStyles.None, CultureInfo.InvariantCulture, out qty) || qty < 1 || qty > 1000000)
                            throw new ArgumentException("Check row " + (saved.Count + 1) + ". Enter item, size, colour and pieces.");
                        if (!seen.Add(name + "\n" + size + "\n" + colour)) throw new ArgumentException("Combine repeated rows for " + name + " " + size + " " + colour + ".");
                        decimal? cost = InvoiceAmount(row.unit_cost), price = InvoiceAmount(row.selling_price);
                        cmd.Parameters.Clear();
                        cmd.CommandText = SelectInventory + " WHERE p.is_archived=0 AND p.name=@n COLLATE NOCASE AND v.size=@s COLLATE NOCASE AND v.colour=@c COLLATE NOCASE LIMIT 2";
                        cmd.Parameters.AddWithValue("@n", name);
                        cmd.Parameters.AddWithValue("@s", size);
                        cmd.Parameters.AddWithValue("@c", colour);
                        InventoryItem existing = null;
                        using (var reader = cmd.ExecuteReader())
                        {
                            if (reader.Read()) existing = ReadItem(reader);
                            if (reader.Read()) throw new ArgumentException("More than one match for " + name + ". Use Receive stock by barcode.");
                        }
                        if (existing != null)
                        {
                            if((cost??existing.CostPrice??0)<=0 || (price??existing.SellingPrice)<=0) throw new ArgumentException("Check both prices for "+name);
                            if (price.HasValue && price.Value != existing.SellingPrice){
                                if(stockDraft==null) throw new ArgumentException("Price differs for " + name + ". Clear the selling price to keep the current price.");
                                cmd.CommandText="UPDATE product_variants SET selling_price_minor=@newPrice WHERE id=@variant";
                                cmd.Parameters.AddWithValue("@newPrice",MoneyToMinor(price,true));
                                cmd.Parameters.AddWithValue("@variant",existing.VariantId);
                                cmd.ExecuteNonQuery();
                            }
                            ApplyStock(db, tx, actor, existing.Barcode, qty, "Invoice " + reference.Trim(), MoneyToMinor(cost));
                            saved.Add(ReadVariantSnapshot(db, tx, existing.VariantId));
                        }
                        else
                        {
                            if (!price.HasValue || price <= 0) throw new ArgumentException("Enter a selling price for new item " + name + ".");
                            if(!cost.HasValue || cost<=0) throw new ArgumentException("Enter a cost price for "+name+".");
                            var draft = stockDraft ?? new ProductDraft { Name = name, Category = "Other", LowStockThreshold = 2 };
                            var variants = new List<VariantDraft> { new VariantDraft { Size = size, Colour = colour, InitialQuantity = qty, CostPrice = cost, SellingPrice = price.Value } };
                            ValidateProduct(draft, variants);
                            saved.Add(CreateProductWithinTransaction(db, tx, actor, draft, variants, now)[0]);
                        }
                    }
                    tx.Commit();
                }
            }
            return saved;
        }

        private static decimal? InvoiceAmount(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return null;
            decimal amount;
            if (!Decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount) || amount < 0 || Decimal.Round(amount,2) != amount)
                throw new ArgumentException("Use plain rupee amounts, for example 205.50.");
            return amount;
        }

        internal MobileStockCommandResult ApplyMobileStockCommand(string adminToken, string eventId, string barcode, int quantityDelta, string reason)
        {
            var actor = RequireAdmin(adminToken);
            Guid parsedEvent;
            if (!Guid.TryParse(eventId, out parsedEvent)) throw new ArgumentException("A valid mobile command ID is required.", "eventId");
            if (quantityDelta == 0 || Math.Abs((long)quantityDelta) > 1000000) throw new ArgumentOutOfRangeException("quantityDelta");
            barcode = (barcode ?? String.Empty).Trim();
            reason = (reason ?? String.Empty).Trim();
            if (barcode.Length == 0 || barcode.Length > 64 || reason.Length == 0 || reason.Length > 200) throw new ArgumentException("The mobile stock command is invalid.");

            var normalizedId = parsedEvent.ToString("N");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    MobileStockCommandResult priorResult = null;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "SELECT result, reason, variant_id FROM sync_command_receipts WHERE event_id = @event";
                        command.Parameters.AddWithValue("@event", normalizedId);
                        using (var reader = command.ExecuteReader())
                            if (reader.Read())
                                priorResult = new MobileStockCommandResult { Applied = reader.GetString(0) == "applied", Reason = reader.GetString(1), VariantId = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2) };
                    }
                    if (priorResult != null) { transaction.Commit(); return priorResult; }

                    InventoryItem item = null;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = SelectInventory + " WHERE v.barcode = @barcode COLLATE NOCASE AND p.is_archived = 0";
                        command.Parameters.AddWithValue("@barcode", barcode);
                        using (var reader = command.ExecuteReader()) if (reader.Read()) item = ReadItem(reader);
                    }
                    var result = new MobileStockCommandResult { Applied = false, Reason = "No active local variant matches this barcode.", VariantId = item == null ? (long?)null : item.VariantId };
                    var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    if (item != null)
                    {
                        var nextQuantity = (long)item.Quantity + quantityDelta;
                        if (nextQuantity < 0 || nextQuantity > Int32.MaxValue)
                            result.Reason = "The requested adjustment would create an invalid local stock balance.";
                        else
                        {
                            using (var command = connection.CreateCommand())
                            {
                                command.Transaction = transaction;
                                command.CommandText = "UPDATE product_variants SET on_hand=@quantity,updated_utc=@updated WHERE id=@id";
                                command.Parameters.AddWithValue("@quantity", (int)nextQuantity);
                                command.Parameters.AddWithValue("@updated", now);
                                command.Parameters.AddWithValue("@id", item.VariantId);
                                command.ExecuteNonQuery();
                            }
                            item.Quantity = (int)nextQuantity;
                            InsertMovementMinor(connection, transaction, item.VariantId, "adjustment", quantityDelta,
                                item.CostPrice.HasValue ? (long?)MoneyToMinor(item.CostPrice) : null,
                                "Mobile stock adjustment: " + reason, actor.UserId, now, "mobile:" + normalizedId);
                            OutboxService.AddProductSnapshot(connection, transaction, item, now, false);
                            result.Applied = true;
                            result.Reason = String.Empty;
                            AuditWriter.Write(connection, transaction, actor.UserId, "mobile_stock_adjustment_applied", "product_variant", item.VariantId.ToString(CultureInfo.InvariantCulture), "{\"eventId\":\"" + normalizedId + "\"}");
                        }
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO sync_command_receipts(event_id,result,reason,processed_utc,variant_id) VALUES (@event,@result,@reason,@processed,@variant)";
                        command.Parameters.AddWithValue("@event", normalizedId);
                        command.Parameters.AddWithValue("@result", result.Applied ? "applied" : "rejected");
                        command.Parameters.AddWithValue("@reason", result.Reason);
                        command.Parameters.AddWithValue("@processed", now);
                        command.Parameters.AddWithValue("@variant", (object)result.VariantId ?? DBNull.Value);
                        command.ExecuteNonQuery();
                    }
                    if (!result.Applied)
                        AuditWriter.Write(connection, transaction, actor.UserId, "mobile_stock_adjustment_rejected", "product_variant", result.VariantId.HasValue ? result.VariantId.Value.ToString(CultureInfo.InvariantCulture) : barcode, "{\"eventId\":\"" + normalizedId + "\"}");
                    transaction.Commit();
                    return result;
                }
            }
        }

        internal MobileStockCommandResult ApplyMobileProductCommand(string adminToken, string eventId, ProductDraft product, IList<VariantDraft> variants)
        {
            var actor = RequireAdmin(adminToken);
            Guid parsedEvent;
            if (!Guid.TryParse(eventId, out parsedEvent)) throw new ArgumentException("A valid mobile command ID is required.", "eventId");
            var normalizedId = parsedEvent.ToString("N");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    MobileStockCommandResult prior = null;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "SELECT result,reason,variant_id FROM sync_command_receipts WHERE event_id=@event";
                        command.Parameters.AddWithValue("@event", normalizedId);
                        using (var reader = command.ExecuteReader())
                            if (reader.Read()) prior = new MobileStockCommandResult { Applied = reader.GetString(0) == "applied", Reason = reader.GetString(1), VariantId = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2) };
                    }
                    if (prior != null) { transaction.Commit(); return prior; }

                    var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    IList<InventoryItem> created = null;
                    var result = new MobileStockCommandResult { Applied = false, Reason = String.Empty };
                    try
                    {
                        ValidateProduct(product, variants);
                    }
                    catch (ArgumentException error)
                    {
                        result.Reason = error.Message.Length > 240 ? error.Message.Substring(0, 240) : error.Message;
                    }
                    if (String.IsNullOrEmpty(result.Reason))
                    {
                        created = CreateProductWithinTransaction(connection, transaction, actor, product, variants, now);
                        result.Applied = true;
                        result.VariantId = created[0].VariantId;
                        AuditWriter.Write(connection, transaction, actor.UserId, "mobile_product_creation_applied", "product", created[0].ProductId.ToString(CultureInfo.InvariantCulture), "{\"eventId\":\"" + normalizedId + "\"}");
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO sync_command_receipts(event_id,result,reason,processed_utc,variant_id) VALUES (@event,@result,@reason,@processed,@variant)";
                        command.Parameters.AddWithValue("@event", normalizedId);
                        command.Parameters.AddWithValue("@result", result.Applied ? "applied" : "rejected");
                        command.Parameters.AddWithValue("@reason", result.Reason);
                        command.Parameters.AddWithValue("@processed", now);
                        command.Parameters.AddWithValue("@variant", (object)result.VariantId ?? DBNull.Value);
                        command.ExecuteNonQuery();
                    }
                    if (!result.Applied)
                        AuditWriter.Write(connection, transaction, actor.UserId, "mobile_product_creation_rejected", "product", normalizedId, "{\"eventId\":\"" + normalizedId + "\"}");
                    transaction.Commit();
                    return result;
                }
            }
        }

        internal void ArchiveProduct(string adminToken, long productId)
        {
            var actor = RequireAdmin(adminToken);
            if (productId <= 0)
                throw new ArgumentOutOfRangeException("productId");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "UPDATE products SET is_archived = 1, updated_utc = @updated WHERE id = @id AND is_archived = 0";
                        command.Parameters.AddWithValue("@updated", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                        command.Parameters.AddWithValue("@id", productId);
                        if (command.ExecuteNonQuery() != 1)
                            throw new InvalidOperationException("Product was not found or is already archived.");
                    }
                    var archivedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    foreach (var item in ReadProductVariants(connection, transaction, productId))
                        OutboxService.AddProductSnapshot(connection, transaction, item, archivedAt, true);
                    AuditWriter.Write(connection, transaction, actor.UserId, "product_archived", "product", productId.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                }
            }
        }

        internal ProductTemplate SaveTemplate(string adminToken, string name, string description, string category)
        {
            var actor = RequireAdmin(adminToken);
            name = (name ?? String.Empty).Trim();
            description = (description ?? String.Empty).Trim();
            category = (category ?? String.Empty).Trim();
            if (name.Length < 1 || name.Length > 100 || category.Length < 1 || category.Length > 100 || description.Length > 2000)
                throw new ArgumentException("Template name/category and description are invalid.");

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO product_templates(name, description, category, created_by, created_utc) VALUES (@name, @description, @category, @actor, @created)";
                        command.Parameters.AddWithValue("@name", name);
                        command.Parameters.AddWithValue("@description", description);
                        command.Parameters.AddWithValue("@category", category);
                        command.Parameters.AddWithValue("@actor", actor.UserId);
                        command.Parameters.AddWithValue("@created", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                        command.ExecuteNonQuery();
                    }
                    var id = LastInsertId(connection, transaction);
                    AuditWriter.Write(connection, transaction, actor.UserId, "product_template_created", "product_template", id.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                    return new ProductTemplate { Id = id, Name = name, Description = description, Category = category, CreatedUtc = DateTime.UtcNow };
                }
            }
        }

        internal IList<ProductTemplate> SearchTemplates(string adminToken, string searchText)
        {
            RequireAdmin(adminToken);
            var term = "%" + (searchText ?? String.Empty).Trim() + "%";
            var result = new List<ProductTemplate>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id, name, description, category, created_utc FROM product_templates WHERE name LIKE @term OR description LIKE @term OR category LIKE @term ORDER BY name COLLATE NOCASE LIMIT 100";
                    command.Parameters.AddWithValue("@term", term);
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            result.Add(new ProductTemplate
                            {
                                Id = reader.GetInt64(0), Name = reader.GetString(1), Description = reader.GetString(2), Category = reader.GetString(3),
                                CreatedUtc = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                            });
                        }
                    }
                }
            }
            return result;
        }

        internal IList<StockMovement> GetMovements(string adminToken, string barcode)
        {
            RequireAdmin(adminToken);
            var movements = new List<StockMovement>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT m.event_id, m.variant_id, m.movement_type, m.quantity_delta, m.unit_cost_minor, m.reason, m.actor_user_id, m.created_utc
FROM stock_movements m JOIN product_variants v ON v.id = m.variant_id WHERE v.barcode = @barcode COLLATE NOCASE ORDER BY m.id";
                    command.Parameters.AddWithValue("@barcode", (barcode ?? String.Empty).Trim());
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            movements.Add(new StockMovement
                            {
                                EventId = reader.GetString(0), VariantId = reader.GetInt64(1), MovementType = reader.GetString(2), QuantityDelta = reader.GetInt32(3),
                                UnitCostSnapshot = reader.IsDBNull(4) ? (decimal?)null : MinorToMoney(reader.GetInt64(4)), Reason = reader.GetString(5),
                                ActorUserId = reader.IsDBNull(6) ? (long?)null : reader.GetInt64(6),
                                CreatedUtc = DateTime.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                            });
                        }
                    }
                }
            }
            return movements;
        }

        private AuthSession RequireAdmin(string token)
        {
            var actor = RequireSession(token);
            PermissionPolicy.Require(actor.Role, Permission.ManageInventory);
            return actor;
        }

        private AuthSession RequireSession(string token)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null)
                throw new UnauthorizedAccessException("A valid user session is required.");
            return actor;
        }

        private static void ValidateProduct(ProductDraft product, IList<VariantDraft> variants)
        {
            if (product == null)
                throw new ArgumentNullException("product");
            if (String.IsNullOrWhiteSpace(product.Name) || product.Name.Trim().Length > 120)
                throw new ArgumentException("Product name must contain 1 to 120 characters.", "product");
            if (String.IsNullOrWhiteSpace(product.Category) || product.Category.Trim().Length > 100)
                throw new ArgumentException("Category must contain 1 to 100 characters.", "product");
            if ((product.Description ?? String.Empty).Length > 2000)
                throw new ArgumentException("Description cannot exceed 2,000 characters.", "product");
            if (product.LowStockThreshold < 0 || product.LowStockThreshold > 1000000)
                throw new ArgumentOutOfRangeException("product", "Low-stock threshold is invalid.");
            if (variants == null || variants.Count == 0 || variants.Count > 500)
                throw new ArgumentException("A product must contain 1 to 500 variants.", "variants");

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var variant in variants)
            {
                if (variant == null || String.IsNullOrWhiteSpace(variant.Size) || variant.Size.Trim().Length > 20 || String.IsNullOrWhiteSpace(variant.Colour) || variant.Colour.Trim().Length > 40)
                    throw new ArgumentException("Every variant requires a size and colour.", "variants");
                if (variant.InitialQuantity < 0 || variant.InitialQuantity > 1000000)
                    throw new ArgumentOutOfRangeException("variants", "Initial quantity is invalid.");
                MoneyToMinor(variant.CostPrice);
                MoneyToMinor(variant.SellingPrice, true);
                var key = variant.Size.Trim() + "\u001f" + variant.Colour.Trim();
                if (!keys.Add(key))
                    throw new ArgumentException("Size and colour combinations must be unique for a product.", "variants");
            }
        }

        private static void ValidatePage(int page, int pageSize)
        {
            if (page < 1)
                throw new ArgumentOutOfRangeException("page", "Page must be at least one.");
            if (pageSize < 1 || pageSize > 100)
                throw new ArgumentOutOfRangeException("pageSize", "Page size must be between 1 and 100.");
        }

        private static long? MoneyToMinor(decimal? amount, bool mustBePositive = false)
        {
            if (!amount.HasValue)
            {
                if (mustBePositive)
                    throw new ArgumentException("Selling price is required.");
                return null;
            }
            if (amount.Value < 0 || (mustBePositive && amount.Value <= 0) || amount.Value > 999999999.99m)
                throw new ArgumentOutOfRangeException("amount", "Money amount is outside the supported range.");
            var minor = checked((long)Decimal.Round(amount.Value * 100m, 0, MidpointRounding.AwayFromZero));
            if (mustBePositive && minor <= 0)
                throw new ArgumentOutOfRangeException("amount", "Selling price must be at least one minor currency unit.");
            return minor;
        }

        private static decimal MinorToMoney(long? amount)
        {
            return amount.HasValue ? amount.Value / 100m : 0m;
        }

        private static decimal MinorToMoney(long amount)
        {
            return amount / 100m;
        }

        private static InventoryItem ReadVariantSnapshot(SQLiteConnection connection, SQLiteTransaction transaction, long variantId)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = SelectInventory + " WHERE v.id = @id";
                command.Parameters.AddWithValue("@id", variantId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("Updated inventory snapshot could not be loaded.");
                    return ReadItem(reader);
                }
            }
        }

        private static IList<InventoryItem> ReadProductVariants(SQLiteConnection connection, SQLiteTransaction transaction, long productId)
        {
            var items = new List<InventoryItem>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = SelectInventory + " WHERE p.id = @id ORDER BY v.id";
                command.Parameters.AddWithValue("@id", productId);
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) items.Add(ReadItem(reader));
            }
            return items;
        }

        private static InventoryItem ReadItem(SQLiteDataReader reader)
        {
            return new InventoryItem
            {
                ProductId = reader.GetInt64(0), VariantId = reader.GetInt64(1), Name = reader.GetString(2), Description = reader.GetString(3), Category = reader.GetString(4),
                Size = reader.GetString(5), Colour = reader.GetString(6), Barcode = reader.GetString(7),
                CostPrice = reader.IsDBNull(8) ? (decimal?)null : MinorToMoney(reader.GetInt64(8)), SellingPrice = MinorToMoney(reader.GetInt64(9)),
                Quantity = reader.GetInt32(10), LowStockThreshold = reader.GetInt32(11), IsArchived = reader.GetInt32(12) == 1, Received = reader.GetInt32(13)
            };
        }

        private const string InventoryFields = @"SELECT p.id, v.id, p.name, p.description, p.category, v.size, v.colour, v.barcode,
v.cost_price_minor, v.selling_price_minor, v.on_hand, p.low_stock_threshold, p.is_archived,
";
        private const string SelectInventory=InventoryFields+"COALESCE((SELECT "+ReceiptCount+
            " FROM stock_movements m WHERE m.variant_id=v.id AND "+PositiveAddition+@" ORDER BY m.id DESC LIMIT 1),0)
FROM product_variants v JOIN products p ON p.id = v.product_id";

        private static string GenerateUniqueBarcode(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var bytes = new byte[7];
                using (var random = RandomNumberGenerator.Create())
                    random.GetBytes(bytes);
                var builder = new StringBuilder("G");
                foreach (var value in bytes)
                    builder.Append(alphabet[value % alphabet.Length]);
                var barcode = builder.ToString();
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "SELECT EXISTS(SELECT 1 FROM product_variants WHERE barcode = @barcode)";
                    command.Parameters.AddWithValue("@barcode", barcode);
                    if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
                        return barcode;
                }
            }
            throw new InvalidOperationException("Could not generate a unique barcode.");
        }

        private static void InsertMovement(SQLiteConnection connection, SQLiteTransaction transaction, long variantId, string movementType, int delta, decimal? unitCost, string reason, long actorId, string now)
        {
            InsertMovementMinor(connection, transaction, variantId, movementType, delta, MoneyToMinor(unitCost), reason, actorId, now);
        }

        private static void InsertMovementMinor(SQLiteConnection connection, SQLiteTransaction transaction, long variantId, string movementType, int delta, long? unitCostMinor, string reason, long actorId, string now, string movementEventId = null)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO stock_movements(event_id, variant_id, movement_type, quantity_delta, unit_cost_minor, reason, actor_user_id, created_utc)
VALUES (@eventId, @variantId, @type, @delta, @cost, @reason, @actor, @created)";
                command.Parameters.AddWithValue("@eventId", movementEventId ?? Guid.NewGuid().ToString("N"));
                command.Parameters.AddWithValue("@variantId", variantId);
                command.Parameters.AddWithValue("@type", movementType);
                command.Parameters.AddWithValue("@delta", delta);
                command.Parameters.AddWithValue("@cost", (object)unitCostMinor ?? DBNull.Value);
                command.Parameters.AddWithValue("@reason", reason);
                command.Parameters.AddWithValue("@actor", actorId);
                command.Parameters.AddWithValue("@created", now);
                command.ExecuteNonQuery();
            }
        }

        private static long LastInsertId(SQLiteConnection connection, SQLiteTransaction transaction)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT last_insert_rowid()";
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }
    }
}
