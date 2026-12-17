# Supabase setup for a fresh test project

1. Use a new free project in Mumbai if available. Leave the Data API disabled if no other application needs it.
2. Run [the migration](migrations/20261217000000_shop.sql) as one transaction in the SQL editor or apply it with the Supabase CLI. It creates five cloud tables, enables row-level security and denies direct mobile and anonymous access. Do not run against an unrelated database.
3. Keep the PostgreSQL connection string in the backend deployment secret DATABASE_URL only. Use the session pooler if IPv4 is required. Require TLS. Do not put passwords or database keys in Git, Expo or the desktop application.
4. From backend, install the package and run python -m app.create_cloud_admin interactively with that environment. Keep the generated store ID. The demo cashier is separate.
5. Follow [backend instructions](../backend/README.md) to host FastAPI over HTTPS. Use its URL in the clients. Hosting the database alone does not run the API.
6. Verify sample sales and refunds from the desktop against the Android reports before using shop records. Keep independent backups.
