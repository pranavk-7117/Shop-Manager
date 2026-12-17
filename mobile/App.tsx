import { StatusBar } from 'expo-status-bar';
import * as Crypto from 'expo-crypto';
import * as SecureStore from 'expo-secure-store';
import * as ImagePicker from 'expo-image-picker';
import { ImageManipulator, SaveFormat } from 'expo-image-manipulator';
import type { ImageResult } from 'expo-image-manipulator';
import { formatMinorUnits, parseRupeesToMinor } from './money';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  ActivityIndicator,
  FlatList,
  Image,
  Pressable,
  RefreshControl,
  SafeAreaView,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from 'react-native';

type Session = {
  server: string;
  storeId: string;
  username: string;
  token: string;
  expiresAt: string;
};

type SaleEvent = {
  eventId: string;
  total_amount: string;
  payload: {
    billNumber: string;
    paymentMethod: 'Cash' | 'UPI';
    createdUtc: string;
    lines: Array<{ productName: string; size: string; colour: string; quantity: number }>;
  };
};

type Dashboard = {
  from_date: string;
  to_date: string;
  sale_count: number;
  gross_sales: string;
  net_sales: string;
  return_count: number;
  exchange_count: number;
  refunds: string;
  cash_sales: string;
  upi_sales: string;
  gross_profit: string | null;
  expenses: string;
  operating_profit: string | null;
};

type InventoryItem = {
  barcode?: string;
  productName?: string;
  size?: string;
  colour?: string;
  onHand?: number;
  category?: string;
};
type ProductCreationPayload = {
  event_id: string;
  product_name: string;
  description: string;
  category: string;
  low_stock_threshold: number;
  reviewed_by_admin: true;
  occurred_utc: string;
  variants: Array<{ size: string; colour: string; initial_quantity: number; cost_minor: number | null; selling_minor: number }>;
};
type StockAdjustmentPayload = {
  event_id: string;
  barcode: string;
  quantity_delta: number;
  reason: string;
  occurred_utc: string;
};
type ProductVariantForm = { size: string; colour: string; quantity: string; cost: string; selling: string };

type EmployeeData = {
  profiles: Array<{ payload: Record<string, unknown> }>;
  transactions: Array<{ payload: Record<string, unknown> }>;
  attendance: Array<{ payload: Record<string, unknown> }>;
};

type ExpenseData = { items: Array<{ eventId: string; payload: Record<string, unknown> }> };
type ReportsData = {
  top_products: Array<{ barcode: string; productName: string; quantity: number; sales: string }>;
  categories: Array<{ category: string; quantity: number; sales: string }>;
  daily_trend: Array<{ date: string; net_sales: string }>;
  stock_value: string;
  variants_with_unknown_cost: number;
  low_stock: InventoryItem[];
  low_stock_count: number;
};
type SyncStatusData = {
  accepted_event_counts: Record<string, number>;
  latest_received_by_type: Record<string, string | null>;
  last_received_at: string | null;
  status_scope: string;
};

type Tab = 'Dashboard' | 'Sales' | 'Inventory' | 'Employees' | 'Expenses' | 'Reports' | 'Sync';

const STORE_KEYS = {
  server: 'gm.api.server',
  storeId: 'gm.api.storeId',
  username: 'gm.api.username',
  token: 'gm.api.token',
  expiresAt: 'gm.api.expiresAt',
};

function dateToday(): string {
  const now = new Date();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${now.getFullYear()}-${month}-${day}`;
}

function money(value: string | null | undefined): string {
  return value == null ? 'Unavailable' : `₹${value}`;
}

function moneyMinor(value: unknown): string {
  const formatted = formatMinorUnits(value);
  return formatted == null ? 'Unavailable' : `₹${formatted}`;
}

export default function App() {
  const [session, setSession] = useState<Session | null>(null);
  const [server, setServer] = useState('');
  const [storeId, setStoreId] = useState('');
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [tab, setTab] = useState<Tab>('Dashboard');
  const [fromDate, setFromDate] = useState(dateToday());
  const [toDate, setToDate] = useState(dateToday());
  const [dashboard, setDashboard] = useState<Dashboard | null>(null);
  const [sales, setSales] = useState<SaleEvent[]>([]);
  const [inventory, setInventory] = useState<InventoryItem[]>([]);
  const [employees, setEmployees] = useState<EmployeeData | null>(null);
  const [expenses, setExpenses] = useState<ExpenseData | null>(null);
  const [reports, setReports] = useState<ReportsData | null>(null);
  const [syncStatus, setSyncStatus] = useState<SyncStatusData | null>(null);
  const [status, setStatus] = useState('');
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    let active = true;
    (async () => {
      try {
        const [savedServer, savedStore, savedUser, savedToken, savedExpiry] = await Promise.all([
          SecureStore.getItemAsync(STORE_KEYS.server),
          SecureStore.getItemAsync(STORE_KEYS.storeId),
          SecureStore.getItemAsync(STORE_KEYS.username),
          SecureStore.getItemAsync(STORE_KEYS.token),
          SecureStore.getItemAsync(STORE_KEYS.expiresAt),
        ]);
        if (!active) return;
        if (savedServer) setServer(savedServer);
        if (savedStore) setStoreId(savedStore);
        if (savedUser) setUsername(savedUser);
        if (savedToken && savedExpiry && Date.parse(savedExpiry) > Date.now()) {
          setSession({ server: savedServer || '', storeId: savedStore || '', username: savedUser || '', token: savedToken, expiresAt: savedExpiry });
        } else if (savedToken) {
          await clearSavedSession();
        }
      } catch {
        if (active) setStatus('Secure sign-in storage is unavailable on this device.');
      }
    })();
    return () => { active = false; };
  }, []);

  const apiRequest = useCallback(async (path: string, activeSession: Session) => {
    const response = await fetch(`${activeSession.server}${path}`, {
      headers: { Authorization: `Bearer ${activeSession.token}`, Accept: 'application/json' },
    });
    if (response.status === 401) {
      await clearSavedSession();
      setSession(null);
      throw new Error('Cloud session expired. Sign in again.');
    }
    if (!response.ok) {
      const body = await response.json().catch(() => null) as { detail?: string } | null;
      throw new Error(body?.detail || `Cloud request failed (${response.status}).`);
    }
    return response.json();
  }, []);

  const refresh = useCallback(async () => {
    if (!session) return;
    setLoading(true);
    setStatus('Loading saved cloud data…');
    try {
      if (tab === 'Dashboard') {
        const result = await apiRequest(`/mobile/dashboard?from_date=${encodeURIComponent(fromDate)}&to_date=${encodeURIComponent(toDate)}`, session) as Dashboard;
        setDashboard(result);
      } else if (tab === 'Sales') {
        const result = await apiRequest('/mobile/sales?limit=100', session) as { items: SaleEvent[] };
        setSales(result.items);
      } else if (tab === 'Inventory') {
        const result = await apiRequest('/mobile/inventory?limit=1000', session) as { items: InventoryItem[] };
        setInventory(result.items);
      } else if (tab === 'Employees') {
        setEmployees(await apiRequest('/mobile/employees?limit=500', session) as EmployeeData);
      } else if (tab === 'Expenses') {
        setExpenses(await apiRequest('/mobile/expenses?limit=500', session) as ExpenseData);
      } else if (tab === 'Reports') {
        setReports(await apiRequest(`/mobile/reports?from_date=${encodeURIComponent(fromDate)}&to_date=${encodeURIComponent(toDate)}`, session) as ReportsData);
      } else {
        setSyncStatus(await apiRequest('/mobile/sync-status', session) as SyncStatusData);
      }
      setStatus('Cloud data refreshed.');
    } catch (error) {
      setStatus(error instanceof Error ? error.message : 'Could not load cloud data.');
    } finally {
      setLoading(false);
    }
  }, [apiRequest, fromDate, session, tab, toDate]);

  useEffect(() => { void refresh(); }, [refresh]);

  async function signIn() {
    const normalizedServer = server.trim().replace(/\/+$/, '');
    if (!/^https:\/\//i.test(normalizedServer)) {
      setStatus('Enter the shop cloud API HTTPS address.');
      return;
    }
    if (!storeId.trim() || !username.trim() || password.length < 10) {
      setStatus('Enter the store ID, username and password.');
      return;
    }
    setLoading(true);
    setStatus('Signing in securely…');
    try {
      const response = await fetch(`${normalizedServer}/auth/login`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ store_id: storeId.trim(), username: username.trim(), password }),
      });
      const result = await response.json() as { access_token?: string; expires_at?: string; detail?: string };
      if (!response.ok || !result.access_token || !result.expires_at) throw new Error(result.detail || 'Sign-in failed.');
      const next: Session = { server: normalizedServer, storeId: storeId.trim(), username: username.trim(), token: result.access_token, expiresAt: result.expires_at };
      await Promise.all([
        SecureStore.setItemAsync(STORE_KEYS.server, next.server),
        SecureStore.setItemAsync(STORE_KEYS.storeId, next.storeId),
        SecureStore.setItemAsync(STORE_KEYS.username, next.username),
        SecureStore.setItemAsync(STORE_KEYS.token, next.token),
        SecureStore.setItemAsync(STORE_KEYS.expiresAt, next.expiresAt),
      ]);
      setSession(next);
      setPassword('');
      setStatus('Signed in. Loading saved shop data…');
    } catch (error) {
      setStatus(error instanceof Error ? error.message : 'Cloud sign-in failed.');
    } finally {
      setLoading(false);
    }
  }

  async function signOut() {
    if (session) {
      try {
        await fetch(`${session.server}/auth/logout`, { method: 'POST', headers: { Authorization: `Bearer ${session.token}` } });
      } catch { /* Local sign-out still clears the encrypted token. */ }
    }
    await clearSavedSession();
    setSession(null);
    setDashboard(null);
    setSales([]);
    setInventory([]);
    setEmployees(null);
    setExpenses(null);
    setReports(null);
    setSyncStatus(null);
    setStatus('Signed out.');
  }

  if (!session) {
    return (
      <SafeAreaView style={styles.safe}>
        <StatusBar style="light" />
        <ScrollView contentContainerStyle={styles.loginPage} keyboardShouldPersistTaps="handled">
          <View style={styles.brandMark}><Text style={styles.brandLetter}>G</Text></View>
          <Text style={styles.title}>Garment Manager</Text>
          <Text style={styles.subtitle}>Administrator cloud access</Text>
          <Text style={styles.label}>Secure API address</Text>
          <TextInput value={server} onChangeText={setServer} placeholder="https://shop-api.example.com" placeholderTextColor="#8795A2" autoCapitalize="none" keyboardType="url" style={styles.input} />
          <Text style={styles.label}>Store ID</Text>
          <TextInput value={storeId} onChangeText={setStoreId} placeholder="Store ID from setup" placeholderTextColor="#8795A2" autoCapitalize="none" style={styles.input} />
          <Text style={styles.label}>Username</Text>
          <TextInput value={username} onChangeText={setUsername} placeholder="Admin username" placeholderTextColor="#8795A2" autoCapitalize="none" style={styles.input} />
          <Text style={styles.label}>Password</Text>
          <TextInput value={password} onChangeText={setPassword} placeholder="Cloud password" placeholderTextColor="#8795A2" secureTextEntry style={styles.input} />
          <Pressable onPress={() => void signIn()} disabled={loading} style={({ pressed }) => [styles.primaryButton, pressed && styles.pressed, loading && styles.disabled]}>
            {loading ? <ActivityIndicator color="#FFFFFF" /> : <Text style={styles.primaryButtonText}>Sign in</Text>}
          </Pressable>
          {!!status && <Text style={styles.status}>{status}</Text>}
          <Text style={styles.securityNote}>Sign-in requires HTTPS. The session token is stored in the device secure store.</Text>
        </ScrollView>
      </SafeAreaView>
    );
  }

  return (
    <SafeAreaView style={styles.safe}>
      <StatusBar style="light" />
      <View style={styles.header}>
        <View><Text style={styles.headerTitle}>Garment Manager</Text><Text style={styles.headerSubtitle}>{session.username} · Cloud records</Text></View>
        <Pressable onPress={() => void signOut()} style={styles.signOutButton}><Text style={styles.signOutText}>Sign out</Text></Pressable>
      </View>
      <View style={styles.tabs}>
        {(['Dashboard', 'Sales', 'Inventory', 'Employees', 'Expenses', 'Reports', 'Sync'] as Tab[]).map((item) => (
          <Pressable key={item} onPress={() => setTab(item)} style={[styles.tab, tab === item && styles.activeTab]}>
            <Text style={[styles.tabText, tab === item && styles.activeTabText]}>{item}</Text>
          </Pressable>
        ))}
      </View>
      <ScrollView contentContainerStyle={styles.content} refreshControl={<RefreshControl refreshing={loading} onRefresh={() => void refresh()} tintColor="#245B8F" />}>
        {tab === 'Dashboard' && <DashboardView dashboard={dashboard} fromDate={fromDate} toDate={toDate} setFromDate={setFromDate} setToDate={setToDate} onRefresh={() => void refresh()} />}
        {tab === 'Sales' && <SalesView items={sales} />}
        {tab === 'Inventory' && <InventoryView items={inventory} session={session} apiRequest={apiRequest} onQueued={() => void refresh()} />}
        {tab === 'Employees' && <EmployeeView data={employees} />}
        {tab === 'Expenses' && <ExpenseView data={expenses} />}
        {tab === 'Reports' && <ReportsView data={reports} fromDate={fromDate} toDate={toDate} setFromDate={setFromDate} setToDate={setToDate} onRefresh={() => void refresh()} />}
        {tab === 'Sync' && <SyncStatusView data={syncStatus} onRefresh={() => void refresh()} />}
        {!!status && <Text style={styles.status}>{status}</Text>}
        <Text style={styles.footer}>Cloud-synchronized records are shown here. Events still waiting to sync remain on the shop PC.</Text>
      </ScrollView>
    </SafeAreaView>
  );
}

async function clearSavedSession() {
  await Promise.all(Object.values(STORE_KEYS).map((key) => SecureStore.deleteItemAsync(key).catch(() => undefined)));
}

function DashboardView({ dashboard, fromDate, toDate, setFromDate, setToDate, onRefresh }: {
  dashboard: Dashboard | null;
  fromDate: string;
  toDate: string;
  setFromDate: (value: string) => void;
  setToDate: (value: string) => void;
  onRefresh: () => void;
}) {
  return (
    <View>
      <Text style={styles.sectionTitle}>Sales overview</Text>
      <Text style={styles.sectionHint}>Totals from accepted cloud sales, returns, exchanges and expense events for the selected dates.</Text>
      <View style={styles.dateRow}>
        <TextInput value={fromDate} onChangeText={setFromDate} style={[styles.input, styles.dateInput]} placeholder="YYYY-MM-DD" />
        <TextInput value={toDate} onChangeText={setToDate} style={[styles.input, styles.dateInput]} placeholder="YYYY-MM-DD" />
        <Pressable onPress={onRefresh} style={styles.smallButton}><Text style={styles.smallButtonText}>Apply</Text></Pressable>
      </View>
      {dashboard ? (
        <View>
          <View style={styles.metricGrid}>
            <Metric label="Bills" value={String(dashboard.sale_count)} />
            <Metric label="Gross sales" value={money(dashboard.gross_sales)} />
            <Metric label="Net sales" value={money(dashboard.net_sales)} />
            <Metric label="Returns / exchanges" value={`${dashboard.return_count} / ${dashboard.exchange_count}`} />
            <Metric label="Refunds" value={money(dashboard.refunds)} />
            <Metric label="Cash sales" value={money(dashboard.cash_sales)} />
            <Metric label="UPI sales" value={money(dashboard.upi_sales)} />
            <Metric label="Gross profit" value={money(dashboard.gross_profit)} />
            <Metric label="Expenses" value={money(dashboard.expenses)} />
            <Metric label="Operating profit" value={money(dashboard.operating_profit)} />
          </View>
          <Text style={styles.sectionHint}>Profit appears only when every synced sale line has a saved cost.</Text>
        </View>
      ) : <EmptyState text="No dashboard data is available for this range." />}
    </View>
  );
}

function Metric({ label, value }: { label: string; value: string }) {
  return <View style={styles.metric}><Text style={styles.metricLabel}>{label}</Text><Text style={styles.metricValue}>{value}</Text></View>;
}

function SalesView({ items }: { items: SaleEvent[] }) {
  if (items.length === 0) return <EmptyState text="No sale events have reached the cloud yet." />;
  return <FlatList data={items} scrollEnabled={false} keyExtractor={(item) => item.eventId} renderItem={({ item }) => (
    <View style={styles.record}>
      <View style={styles.recordTop}><Text style={styles.recordTitle}>{item.payload.billNumber}</Text><Text style={styles.recordAmount}>{money(item.total_amount)}</Text></View>
      <Text style={styles.recordMeta}>{item.payload.paymentMethod} · {new Date(item.payload.createdUtc).toLocaleString()}</Text>
      {item.payload.lines.map((line, index) => <Text key={`${item.eventId}-${index}`} style={styles.recordLine}>{line.productName} · {line.size}/{line.colour} × {line.quantity}</Text>)}
    </View>
  )} />;
}

function InventoryView({ items, session, apiRequest, onQueued }: {
  items: InventoryItem[];
  session: Session;
  apiRequest: (path: string, activeSession: Session) => Promise<unknown>;
  onQueued: () => void;
}) {
  const [barcode, setBarcode] = useState('');
  const [delta, setDelta] = useState('');
  const [reason, setReason] = useState('');
  const [message, setMessage] = useState('');
  const [photoUri, setPhotoUri] = useState<string | null>(null);
  const [photoMessage, setPhotoMessage] = useState('');
  const [photoBase64, setPhotoBase64] = useState<string | null>(null);
  const [capturingPhoto, setCapturingPhoto] = useState(false);
  const [suggestion, setSuggestion] = useState<{ product_name: string; category: string; colour: string; description: string; visible_text: string; barcode_candidate: string; confidence: number; needs_review: boolean } | null>(null);
  const [suggesting, setSuggesting] = useState(false);
  const [sending, setSending] = useState(false);
  const [pendingStockAdjustment, setPendingStockAdjustment] = useState<StockAdjustmentPayload | null>(null);
  const [unreadablePendingStockAdjustment, setUnreadablePendingStockAdjustment] = useState(true);
  const [stockCommandId, setStockCommandId] = useState<string | null>(null);
  const [stockCommandStatus, setStockCommandStatus] = useState('');
  const [productName, setProductName] = useState('');
  const [productCategory, setProductCategory] = useState('');
  const [productDescription, setProductDescription] = useState('');
  const [lowStockThreshold, setLowStockThreshold] = useState('0');
  const [variants, setVariants] = useState<ProductVariantForm[]>([{ size: 'M', colour: '', quantity: '0', cost: '', selling: '' }]);
  const [pendingProductRequest, setPendingProductRequest] = useState<ProductCreationPayload | null>(null);
  const [unreadablePendingRequest, setUnreadablePendingRequest] = useState(true);
  const [productRequestMessage, setProductRequestMessage] = useState('');
  const [creatingProduct, setCreatingProduct] = useState(false);
  const productSubmitLock = useRef(false);
  const [productCommandId, setProductCommandId] = useState<string | null>(null);
  const [productCommandStatus, setProductCommandStatus] = useState('');
  const stockSubmitLock = useRef(false);
  useEffect(() => {
    let active = true;
    Promise.all([
      SecureStore.getItemAsync(`gm.pendingStock.${session.storeId}`),
      SecureStore.getItemAsync(`gm.stockCommand.${session.storeId}`),
    ]).then(([stored, id]) => {
      if (!active) return;
      if (stored !== null) {
        const request = JSON.parse(stored);
        if (!request || typeof request.event_id !== 'string' || !request.event_id) throw new Error('Invalid saved request');
        setPendingStockAdjustment(request);
        setMessage('Retry will send the saved stock request with its original ID and details.');
      } else if (id) {
        setStockCommandStatus('pending_pc_application');
        setStockCommandId(id);
        setMessage('Checking the last stock request. Connect to the cloud to confirm the shop PC result.');
      }
      setUnreadablePendingStockAdjustment(false);
    }).catch(() => {
      if (active) setMessage('Unable to read saved stock requests. Reopen inventory to retry before submitting another request.');
    });
    Promise.all([
      SecureStore.getItemAsync(`gm.pendingProduct.${session.storeId}`),
      SecureStore.getItemAsync(`gm.productCommand.${session.storeId}`),
    ]).then(([stored, id]) => {
      if (!active) return;
      if (stored !== null) {
        const request = JSON.parse(stored);
        if (!request || typeof request.event_id !== 'string' || !request.event_id) throw new Error('Invalid saved request');
        setPendingProductRequest(request);
        setProductRequestMessage('Retry will send the saved product request with its original ID and details.');
      } else if (id) {
        setProductCommandStatus('pending_pc_application');
        setProductCommandId(id);
        setProductRequestMessage('Checking the last product request. Connect to the cloud to confirm the shop PC result.');
      }
      setUnreadablePendingRequest(false);
    }).catch(() => {
      if (active) setProductRequestMessage('Unable to read saved product requests. Reopen inventory to retry before submitting another request.');
    });
    return () => { active = false; };
  }, [session.storeId]);
  useEffect(() => {
    if (!stockCommandId) return;
    let active = true;
    let finished = false;
    let interval: ReturnType<typeof setInterval>;
    const check = async () => {
      if (finished) return;
      try {
        const result = await apiRequest(`/mobile/commands/${encodeURIComponent(stockCommandId)}`, session) as { status?: string; reason?: string };
        if (!active || finished || !result.status) return;
        setStockCommandStatus(result.status);
        if (result.status === 'applied') {
          setMessage('The shop PC applied this stock request to its local ledger. Refresh inventory to see the updated snapshot.');
          finished = true;
          clearInterval(interval);
        } else if (result.status === 'rejected') {
          setMessage(`The shop PC rejected this stock request.${result.reason ? ` Reason: ${result.reason}` : ''}`);
          finished = true;
          clearInterval(interval);
        }
      } catch { /* Preserve the last known state while the network is unavailable. */ }
    };
    interval = setInterval(() => { void check(); }, 15000);
    void check();
    return () => { active = false; clearInterval(interval); };
  }, [apiRequest, session, stockCommandId]);
  useEffect(() => {
    if (!productCommandId) return;
    let active = true;
    let finished = false;
    let interval: ReturnType<typeof setInterval>;
    const check = async () => {
      if (finished) return;
      try {
        const result = await apiRequest(`/mobile/commands/${encodeURIComponent(productCommandId)}`, session) as { status?: string; reason?: string };
        if (!active || finished || !result.status) return;
        setProductCommandStatus(result.status);
        if (result.status === 'applied') {
          setProductRequestMessage('The shop PC created the product. Refresh inventory after the next sync to see the generated barcodes.');
          finished = true;
          clearInterval(interval);
        } else if (result.status === 'rejected') {
          setProductRequestMessage(`The shop PC rejected this product request.${result.reason ? ` Reason: ${result.reason}` : ''} Correct the details and submit a new request.`);
          finished = true;
          clearInterval(interval);
        }
      } catch { /* Preserve the last known state while the network is unavailable. */ }
    };
    interval = setInterval(() => { void check(); }, 15000);
    void check();
    return () => { active = false; clearInterval(interval); };
  }, [apiRequest, productCommandId, session]);
  async function captureProductPhoto() {
    if (capturingPhoto) return;
    setCapturingPhoto(true);
    setPhotoMessage('Preparing a resized photo on this device…');
    try {
      const permission = await ImagePicker.requestCameraPermissionsAsync();
      if (!permission.granted) {
        setPhotoMessage('Camera permission is needed to capture a product photo.');
        return;
      }
      const result = await ImagePicker.launchCameraAsync({ mediaTypes: ['images'], allowsEditing: true, quality: 0.75, base64: false });
      if (result.canceled || !result.assets[0]?.uri) return;

      let optimized: { uri: string; base64?: string } | null = null;
      for (const maxDimension of [1280, 960, 720]) {
        const context = ImageManipulator.manipulate(result.assets[0].uri, { maxWidth: maxDimension, maxHeight: maxDimension });
        let rendered: Awaited<ReturnType<typeof context.renderAsync>> | null = null;
        let candidate: ImageResult | null = null;
        try {
          rendered = await context.renderAsync();
          candidate = await rendered.saveAsync({ format: SaveFormat.JPEG, compress: 0.68, base64: true });
        } finally {
          rendered?.release();
          context.release();
        }
        if (candidate?.base64 && candidate.base64.length <= 6_666_668) {
          optimized = candidate;
          break;
        }
      }
      if (!optimized?.base64) throw new Error('This photo could not be compressed below the 5 MB upload limit. Try a closer, simpler photo.');
      setPhotoUri(optimized.uri);
      setPhotoBase64(optimized.base64);
      setSuggestion(null);
      setPhotoMessage('A resized, compressed copy is ready on this device. It is uploaded only when you request suggestions.');
    } catch (error) {
      setPhotoMessage(error instanceof Error ? error.message : 'Could not prepare the photo. Try again or enter product details manually.');
    } finally {
      setCapturingPhoto(false);
    }
  }
  async function requestPhotoSuggestions() {
    if (!photoBase64) return;
    setSuggesting(true);
    setPhotoMessage('Sending this photo securely for garment suggestions…');
    try {
      const response = await fetch(`${session.server}/mobile/product-image-suggestions`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${session.token}`, 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ image_mime_type: 'image/jpeg', image_base64: photoBase64 }),
      });
      const body = await response.json() as { suggestion?: typeof suggestion; detail?: string };
      if (!response.ok || !body.suggestion) throw new Error(body.detail || `Suggestion request failed (${response.status}).`);
      setSuggestion(body.suggestion);
      setProductName(body.suggestion.product_name);
      setProductCategory(body.suggestion.category);
      setProductDescription(body.suggestion.description);
      setVariants((current) => current.map((variant, index) => index === 0 && !variant.colour ? { ...variant, colour: body.suggestion!.colour } : variant));
      setPhotoMessage('Suggestions are ready. Check and edit every field before using them.');
    } catch (error) {
      setPhotoMessage(error instanceof Error ? error.message : 'Could not analyze this image. Continue with manual entry.');
    } finally { setSuggesting(false); }
  }
  async function submitReviewedProduct() {
    if (creatingProduct || productSubmitLock.current) return;
    let payload = pendingProductRequest;
    if (unreadablePendingRequest || !payload && productCommandStatus === 'pending_pc_application') return;
    if (!payload) {
      const threshold = Number(lowStockThreshold);
      if (!productName.trim() || productName.trim().length > 120 || !productCategory.trim() || productCategory.trim().length > 100 || productDescription.length > 2000 || !Number.isInteger(threshold) || threshold < 0 || threshold > 1_000_000 || variants.length < 1 || variants.length > 20) {
        setProductRequestMessage('Enter a product name/category within the length limits, a valid threshold, and 1–20 variants.');
        return;
      }
      const parsedVariants: ProductCreationPayload['variants'] = [];
      const combinations = new Set<string>();
      for (const variant of variants) {
        const quantity = Number(variant.quantity);
        const costMinor = variant.cost.trim() ? parseRupeesToMinor(variant.cost) : null;
        const sellingMinor = parseRupeesToMinor(variant.selling);
        const combination = `${variant.size.trim().toLocaleLowerCase()}\u001f${variant.colour.trim().toLocaleLowerCase()}`;
        if (!variant.size.trim() || variant.size.trim().length > 20 || !variant.colour.trim() || variant.colour.trim().length > 40 || combinations.has(combination) || !Number.isInteger(quantity) || quantity < 0 || quantity > 1_000_000 || (variant.cost.trim() !== '' && costMinor === null) || (costMinor !== null && costMinor < 0) || sellingMinor === null || sellingMinor <= 0) {
          setProductRequestMessage('Each variant needs a size, colour, whole-unit quantity, and valid rupee prices.');
          return;
        }
        combinations.add(combination);
        if (sellingMinor > 99_999_999_999 || (costMinor ?? 0) > 99_999_999_999) {
          setProductRequestMessage('Unit cost and selling price must each be at most ₹999,999,999.99.');
          return;
        }
        parsedVariants.push({ size: variant.size.trim(), colour: variant.colour.trim(), initial_quantity: quantity, cost_minor: costMinor, selling_minor: sellingMinor });
      }
      payload = {
        event_id: createEventId(), product_name: productName.trim(), description: productDescription.trim(), category: productCategory.trim(),
        low_stock_threshold: threshold, reviewed_by_admin: true, occurred_utc: new Date().toISOString(), variants: parsedVariants,
      };
      productSubmitLock.current = true;
      try { await SecureStore.setItemAsync(`gm.pendingProduct.${session.storeId}`, JSON.stringify(payload)); }
      catch { productSubmitLock.current = false; setProductRequestMessage('Secure storage is unavailable; the request was not sent because a safe retry ID could not be saved.'); return; }
      setPendingProductRequest(payload);
    } else productSubmitLock.current = true;
    setCreatingProduct(true);
    setProductRequestMessage('Sending the reviewed product request to the shop PC…');
    try {
      const response = await fetch(`${session.server}/mobile/product-creation-requests`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${session.token}`, 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(payload),
      });
      const body = await response.json() as { event_id?: string; status?: string; detail?: string };
      if (response.status === 422 && body.detail) {
        await SecureStore.deleteItemAsync(`gm.pendingProduct.${session.storeId}`);
        setPendingProductRequest(null);
        setProductRequestMessage(typeof body.detail === 'string' ? body.detail : 'Request rejected. Check the product details and prices and submit again.');
        return;
      }
      if (!response.ok || body.event_id !== payload.event_id) throw new Error(body.detail || `Product request failed (${response.status}).`);
      await SecureStore.setItemAsync(`gm.productCommand.${session.storeId}`, body.event_id);
      await SecureStore.deleteItemAsync(`gm.pendingProduct.${session.storeId}`);
      setPendingProductRequest(null);
      setProductCommandId(body.event_id);
      setProductCommandStatus('pending_pc_application');
      setProductRequestMessage(`Reviewed request ${body.event_id} is queued for the shop PC.`);
      setProductName(''); setProductCategory(''); setProductDescription(''); setVariants([{ size: 'M', colour: '', quantity: '0', cost: '', selling: '' }]);
    } catch (error) {
      setProductRequestMessage(error instanceof Error ? `${error.message} The exact request is saved on this device; retry without changing its details.` : 'Request status is unknown. The exact request is saved for retry.');
    } finally { productSubmitLock.current = false; setCreatingProduct(false); }
  }
  async function submitAdjustment() {
    if (sending || stockSubmitLock.current || unreadablePendingStockAdjustment || stockCommandStatus === 'pending_pc_application' && !pendingStockAdjustment) return;
    let payload = pendingStockAdjustment;
    if (!payload) {
      const quantityDelta = Number(delta);
      if (!barcode.trim() || !Number.isInteger(quantityDelta) || quantityDelta === 0 || Math.abs(quantityDelta) > 1_000_000 || !reason.trim() || reason.trim().length > 200) {
        setMessage('Enter a barcode, a non-zero whole-unit change, and a reason up to 200 characters.');
        return;
      }
      payload = { event_id: createEventId(), barcode: barcode.trim(), quantity_delta: quantityDelta, reason: reason.trim(), occurred_utc: new Date().toISOString() };
      stockSubmitLock.current = true;
      try { await SecureStore.setItemAsync(`gm.pendingStock.${session.storeId}`, JSON.stringify(payload)); }
      catch { stockSubmitLock.current = false; setMessage('Secure storage is unavailable; the request was not sent because a safe retry ID could not be saved.'); return; }
      setPendingStockAdjustment(payload);
    } else stockSubmitLock.current = true;
    setSending(true);
    setMessage(pendingStockAdjustment ? 'Retrying the saved stock request…' : 'Submitting a stock adjustment request to the cloud…');
    try {
      const result = await fetch(`${session.server}/mobile/stock-adjustments`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${session.token}`, 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(payload),
      });
      const body = await result.json() as { event_id?: string; status?: string; detail?: string };
      if (result.status === 422 && body.detail) {
        await SecureStore.deleteItemAsync(`gm.pendingStock.${session.storeId}`);
        setPendingStockAdjustment(null);
        setMessage(typeof body.detail === 'string' ? body.detail : 'Request rejected. Check the barcode, quantity and reason and submit again.');
        return;
      }
      if (!result.ok || body.event_id !== payload.event_id) throw new Error(body.detail || `Request failed (${result.status}).`);
      await SecureStore.setItemAsync(`gm.stockCommand.${session.storeId}`, body.event_id);
      await SecureStore.deleteItemAsync(`gm.pendingStock.${session.storeId}`);
      setPendingStockAdjustment(null);
      setStockCommandId(body.event_id);
      setStockCommandStatus(body.status || 'pending_pc_application');
      setMessage(`Request ${body.event_id} is queued for the shop PC. Inventory changes only after the PC applies it.`);
      setBarcode(''); setDelta(''); setReason('');
      onQueued();
    } catch (error) {
      setMessage(error instanceof Error ? `${error.message} The exact request is saved on this device; retry without changing its details.` : 'Request status is unknown. The exact request is saved for retry.');
    } finally { stockSubmitLock.current = false; setSending(false); }
  }
  return <View>
    <Text style={styles.sectionTitle}>Stock adjustment request</Text>
    <Text style={styles.sectionHint}>This queues a request for the desktop PC. It does not change cloud or local stock until the PC applies it.</Text>
    <TextInput value={barcode} onChangeText={setBarcode} editable={!pendingStockAdjustment && !sending && stockCommandStatus !== 'pending_pc_application'} placeholder="Scan or enter barcode" placeholderTextColor="#8795A2" autoCapitalize="characters" style={[styles.input, styles.formInput]} />
    <TextInput value={delta} onChangeText={setDelta} editable={!pendingStockAdjustment && !sending && stockCommandStatus !== 'pending_pc_application'} placeholder="Quantity change (e.g. 5 or -2)" placeholderTextColor="#8795A2" keyboardType="numeric" style={[styles.input, styles.formInput]} />
    <TextInput value={reason} onChangeText={setReason} editable={!pendingStockAdjustment && !sending && stockCommandStatus !== 'pending_pc_application'} placeholder="Reason" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
    <Pressable onPress={() => void submitAdjustment()} disabled={sending || unreadablePendingStockAdjustment || stockCommandStatus === 'pending_pc_application' && !pendingStockAdjustment} style={[styles.smallButton, styles.formSubmit, (sending || unreadablePendingStockAdjustment || stockCommandStatus === 'pending_pc_application' && !pendingStockAdjustment) && styles.disabled]}><Text style={styles.smallButtonText}>{sending ? 'Submitting…' : pendingStockAdjustment ? 'Retry saved stock request' : stockCommandStatus === 'pending_pc_application' ? 'Waiting for shop PC' : 'Queue for PC'}</Text></Pressable>
    {!!message && <Text style={styles.status}>{message}</Text>}
    {!!stockCommandStatus && <Text style={styles.recordMeta}>Shop PC request status: {stockCommandStatus.replace(/_/g, ' ')}</Text>}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Product photo</Text>
    <Text style={styles.sectionHint}>The photo is sent to the configured cloud vision provider only when you request suggestions. Suggestions can be wrong; review them and enter product data manually when needed.</Text>
    <Pressable onPress={() => void captureProductPhoto()} disabled={capturingPhoto || !!pendingProductRequest || unreadablePendingRequest} style={[styles.smallButton, styles.formSubmit, (capturingPhoto || !!pendingProductRequest || unreadablePendingRequest) && styles.disabled]}><Text style={styles.smallButtonText}>{capturingPhoto ? 'Preparing photo…' : 'Open camera'}</Text></Pressable>
    <Pressable onPress={() => void requestPhotoSuggestions()} disabled={!photoBase64 || suggesting || !!pendingProductRequest || unreadablePendingRequest} style={[styles.smallButton, styles.formSubmit, (!photoBase64 || suggesting || !!pendingProductRequest || unreadablePendingRequest) && styles.disabled]}><Text style={styles.smallButtonText}>{suggesting ? 'Analyzing…' : 'Get AI suggestions'}</Text></Pressable>
    {!!photoMessage && <Text style={styles.status}>{photoMessage}</Text>}
    {photoUri && <Image source={{ uri: photoUri }} resizeMode="cover" style={styles.productPhoto} />}
    {suggestion && <View style={styles.record}>
      <Text style={styles.recordTitle}>Review AI suggestions · {Math.round(suggestion.confidence * 100)}% confidence</Text>
      <Text style={styles.sectionHint}>Do not save without checking these values against the garment.</Text>
      <TextInput value={suggestion.product_name} onChangeText={(value) => { setSuggestion({ ...suggestion, product_name: value }); setProductName(value); }} placeholder="Product name" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <TextInput value={suggestion.category} onChangeText={(value) => { setSuggestion({ ...suggestion, category: value }); setProductCategory(value); }} placeholder="Category" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <TextInput value={suggestion.colour} onChangeText={(value) => { setSuggestion({ ...suggestion, colour: value }); setVariants((current) => current.map((variant, index) => index === 0 ? { ...variant, colour: value } : variant)); }} placeholder="Colour" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <TextInput value={suggestion.description} onChangeText={(value) => { setSuggestion({ ...suggestion, description: value }); setProductDescription(value); }} placeholder="Description" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <Text style={styles.recordMeta}>Readable tag text (OCR suggestion): {suggestion.visible_text || 'None detected'} · Manual review required</Text>
      <Text style={styles.recordMeta}>Possible barcode digits · verify against the tag; never accepted automatically</Text>
      <TextInput value={suggestion.barcode_candidate} onChangeText={(value) => setSuggestion({ ...suggestion, barcode_candidate: value.replace(/\D/g, '').slice(0, 40) })} keyboardType="number-pad" placeholder="No readable barcode detected" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
    </View>}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>New product entry</Text>
    <Text style={styles.sectionHint}>Review all details and prices. Confirming queues the product for the shop PC; the PC generates barcodes and saves the variants locally.</Text>
    <TextInput value={productName} onChangeText={setProductName} editable={!pendingProductRequest && !creatingProduct} placeholder="Product name" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
    <TextInput value={productCategory} onChangeText={setProductCategory} editable={!pendingProductRequest && !creatingProduct} placeholder="Category" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
    <TextInput value={productDescription} onChangeText={setProductDescription} editable={!pendingProductRequest && !creatingProduct} placeholder="Description" placeholderTextColor="#8795A2" multiline style={[styles.input, styles.formInput]} />
    <TextInput value={lowStockThreshold} onChangeText={setLowStockThreshold} editable={!pendingProductRequest && !creatingProduct} placeholder="Low-stock threshold" placeholderTextColor="#8795A2" keyboardType="numeric" style={[styles.input, styles.formInput]} />
    {variants.map((variant, index) => <View key={`new-variant-${index}`} style={styles.record}>
      <Text style={styles.recordTitle}>Variant {index + 1}</Text>
      <TextInput value={variant.size} onChangeText={(value) => setVariants((current) => current.map((item, i) => i === index ? { ...item, size: value } : item))} editable={!pendingProductRequest && !creatingProduct} placeholder="Size" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <TextInput value={variant.colour} onChangeText={(value) => setVariants((current) => current.map((item, i) => i === index ? { ...item, colour: value } : item))} editable={!pendingProductRequest && !creatingProduct} placeholder="Colour" placeholderTextColor="#8795A2" style={[styles.input, styles.formInput]} />
      <TextInput value={variant.quantity} onChangeText={(value) => setVariants((current) => current.map((item, i) => i === index ? { ...item, quantity: value } : item))} editable={!pendingProductRequest && !creatingProduct} placeholder="Opening quantity" placeholderTextColor="#8795A2" keyboardType="numeric" style={[styles.input, styles.formInput]} />
      <TextInput value={variant.cost} onChangeText={(value) => setVariants((current) => current.map((item, i) => i === index ? { ...item, cost: value } : item))} editable={!pendingProductRequest && !creatingProduct} placeholder="Unit cost in ₹ (optional)" placeholderTextColor="#8795A2" keyboardType="decimal-pad" style={[styles.input, styles.formInput]} />
      <TextInput value={variant.selling} onChangeText={(value) => setVariants((current) => current.map((item, i) => i === index ? { ...item, selling: value } : item))} editable={!pendingProductRequest && !creatingProduct} placeholder="Selling price in ₹" placeholderTextColor="#8795A2" keyboardType="decimal-pad" style={[styles.input, styles.formInput]} />
      {variants.length > 1 && <Pressable onPress={() => setVariants((current) => current.filter((_, i) => i !== index))} disabled={!!pendingProductRequest || creatingProduct} style={styles.secondaryButton}><Text style={styles.secondaryButtonText}>Remove variant</Text></Pressable>}
    </View>)}
    <Pressable onPress={() => setVariants((current) => current.length < 20 ? [...current, { size: '', colour: '', quantity: '0', cost: '', selling: '' }] : current)} disabled={variants.length >= 20 || !!pendingProductRequest || creatingProduct} style={[styles.smallButton, styles.formSubmit, (variants.length >= 20 || !!pendingProductRequest) && styles.disabled]}><Text style={styles.smallButtonText}>Add another size/colour</Text></Pressable>
    <Pressable onPress={() => void submitReviewedProduct()} disabled={creatingProduct || unreadablePendingRequest || productCommandStatus === 'pending_pc_application' && !pendingProductRequest} style={[styles.smallButton, styles.formSubmit, (creatingProduct || unreadablePendingRequest || productCommandStatus === 'pending_pc_application' && !pendingProductRequest) && styles.disabled]}><Text style={styles.smallButtonText}>{creatingProduct ? 'Sending…' : pendingProductRequest ? 'Retry saved product request' : productCommandStatus === 'pending_pc_application' ? 'Waiting for shop PC' : 'Confirm and queue for shop PC'}</Text></Pressable>
    {!!productCommandStatus && <Text style={styles.recordMeta}>Shop PC request status: {productCommandStatus.replace(/_/g, ' ')}</Text>}
    {!!productRequestMessage && <Text style={styles.status}>{productRequestMessage}</Text>}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Cloud inventory</Text>
    {items.length === 0 ? <EmptyState text="No inventory snapshots have been synchronized yet." /> : items.map((item, index) => <View key={item.barcode || String(index)} style={styles.record}>
      <Text style={styles.recordTitle}>{item.productName || 'Product'}</Text>
      <Text style={styles.recordMeta}>{item.size || ''} · {item.colour || ''} · On hand {item.onHand ?? 'Unknown'}</Text>
      <Text style={styles.recordMeta}>{item.category || 'Uncategorized'} · {item.barcode || 'No barcode'}</Text>
    </View>)}
  </View>;
}

function createEventId(): string {
  return Crypto.randomUUID();
}

function EmployeeView({ data }: { data: EmployeeData | null }) {
  const profiles = data?.profiles || [];
  const transactions = data?.transactions || [];
  const attendance = data?.attendance || [];
  if (!data || (profiles.length === 0 && transactions.length === 0 && attendance.length === 0)) return <EmptyState text="No employee or attendance events have synchronized yet." />;
  return <View>
    <Text style={styles.sectionTitle}>Employee profiles</Text>
    {profiles.map((item, index) => <View key={`p-${index}`} style={styles.record}><Text style={styles.recordTitle}>{String(item.payload.employeeName || 'Employee')}</Text><Text style={styles.recordMeta}>{String(item.payload.employeeCode || '')} · {String(item.payload.jobTitle || '')} · {item.payload.isActive === false ? 'Inactive' : 'Active'}</Text></View>)}
    <Text style={styles.sectionTitle}>Employee transactions</Text>
    {transactions.map((item, index) => <View key={`t-${index}`} style={styles.record}><Text style={styles.recordTitle}>{String(item.payload.employeeName || 'Employee')}</Text><Text style={styles.recordMeta}>{String(item.payload.transactionType || 'Transaction')} · {moneyMinor(item.payload.amountMinor)}</Text></View>)}
    <Text style={styles.sectionTitle}>Attendance</Text>
    {attendance.map((item, index) => <View key={`a-${index}`} style={styles.record}><Text style={styles.recordTitle}>{String(item.payload.employeeName || 'Employee')}</Text><Text style={styles.recordMeta}>{String(item.payload.workDate || '')} · {String(item.payload.status || '')}</Text></View>)}
  </View>;
}

function ExpenseView({ data }: { data: ExpenseData | null }) {
  const items = data?.items || [];
  if (items.length === 0) return <EmptyState text="No expenses have synchronized to the cloud yet." />;
  return <View>
    <Text style={styles.sectionTitle}>Business expenses</Text>
    {items.map((item) => <View key={item.eventId} style={styles.record}>
      <View style={styles.recordTop}><Text style={styles.recordTitle}>{String(item.payload.category || 'Expense')}</Text><Text style={styles.recordAmount}>{moneyMinor(item.payload.amountMinor)}</Text></View>
      <Text style={styles.recordMeta}>{String(item.payload.description || '')} · {String(item.payload.occurredUtc || '')}</Text>
    </View>)}
  </View>;
}

function ReportsView({ data, fromDate, toDate, setFromDate, setToDate, onRefresh }: {
  data: ReportsData | null;
  fromDate: string;
  toDate: string;
  setFromDate: (value: string) => void;
  setToDate: (value: string) => void;
  onRefresh: () => void;
}) {
  if (!data) return <EmptyState text="Select a date range and load cloud reports." />;
  return <View>
    <Text style={styles.sectionTitle}>Business reports</Text>
    <Text style={styles.sectionHint}>Computed from sale and inventory events received by the cloud.</Text>
    <View style={styles.dateRow}>
      <TextInput value={fromDate} onChangeText={setFromDate} style={[styles.input, styles.dateInput]} placeholder="YYYY-MM-DD" />
      <TextInput value={toDate} onChangeText={setToDate} style={[styles.input, styles.dateInput]} placeholder="YYYY-MM-DD" />
      <Pressable onPress={onRefresh} style={styles.smallButton}><Text style={styles.smallButtonText}>Apply</Text></Pressable>
    </View>
    <View style={styles.metricGrid}>
      <Metric label="Stock value" value={money(data.stock_value)} />
      <Metric label="Low stock variants" value={String(data.low_stock_count)} />
      <Metric label="Cost not recorded" value={String(data.variants_with_unknown_cost)} />
    </View>
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Top products</Text>
    {data.top_products.length === 0 ? <Text style={styles.sectionHint}>No synced sales in this date range.</Text> : data.top_products.map((item) => <View key={item.barcode} style={styles.record}><View style={styles.recordTop}><Text style={styles.recordTitle}>{item.productName}</Text><Text style={styles.recordAmount}>{money(item.sales)}</Text></View><Text style={styles.recordMeta}>{item.quantity} net units · {item.barcode}</Text></View>)}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Categories</Text>
    {data.categories.map((item) => <View key={item.category} style={styles.record}><View style={styles.recordTop}><Text style={styles.recordTitle}>{item.category}</Text><Text style={styles.recordAmount}>{money(item.sales)}</Text></View><Text style={styles.recordMeta}>{item.quantity} units</Text></View>)}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Daily trend</Text>
    {data.daily_trend.map((item) => <View key={item.date} style={styles.record}><View style={styles.recordTop}><Text style={styles.recordTitle}>{item.date}</Text><Text style={styles.recordAmount}>{money(item.net_sales)}</Text></View></View>)}
    <Text style={[styles.sectionTitle, styles.reportHeading]}>Low stock</Text>
    {data.low_stock.length === 0 ? <Text style={styles.sectionHint}>No low-stock variants were synchronized.</Text> : data.low_stock.map((item) => <View key={item.barcode} style={styles.record}><Text style={styles.recordTitle}>{item.productName}</Text><Text style={styles.recordMeta}>{item.size} · {item.colour} · On hand {item.onHand}</Text></View>)}
  </View>;
}

function SyncStatusView({ data, onRefresh }: { data: SyncStatusData | null; onRefresh: () => void }) {
  if (!data) return <EmptyState text="Cloud receipt status has not been loaded." />;
  const rows = Object.entries(data.accepted_event_counts).sort(([left], [right]) => left.localeCompare(right));
  return <View>
    <Text style={styles.sectionTitle}>Cloud sync status</Text>
    <Text style={styles.sectionHint}>Last cloud receipt: {data.last_received_at ? new Date(data.last_received_at).toLocaleString() : 'No events received'}</Text>
    <Pressable onPress={onRefresh} style={[styles.smallButton, styles.syncRefresh]}><Text style={styles.smallButtonText}>Refresh cloud status</Text></Pressable>
    {rows.length === 0 ? <EmptyState text="The cloud has not accepted any business events yet." /> : rows.map(([kind, count]) => <View key={kind} style={styles.record}><View style={styles.recordTop}><Text style={styles.recordTitle}>{kind.replaceAll('_', ' ')}</Text><Text style={styles.recordAmount}>{count}</Text></View><Text style={styles.recordMeta}>Latest receipt: {data.latest_received_by_type[kind] ? new Date(data.latest_received_by_type[kind] as string).toLocaleString() : 'Unknown'}</Text></View>)}
    <Text style={styles.securityNote}>{data.status_scope} For unsent counts, check the desktop Billing screen.</Text>
  </View>;
}

function EmptyState({ text }: { text: string }) {
  return <View style={styles.empty}><Text style={styles.emptyTitle}>Nothing to show yet</Text><Text style={styles.emptyText}>{text}</Text></View>;
}

const styles = StyleSheet.create({
  safe: { flex: 1, backgroundColor: '#F3F6F9' },
  loginPage: { flexGrow: 1, justifyContent: 'center', padding: 24 },
  brandMark: { width: 54, height: 54, borderRadius: 16, backgroundColor: '#245B8F', alignItems: 'center', justifyContent: 'center', marginBottom: 16 },
  brandLetter: { fontSize: 28, fontWeight: '800', color: '#FFFFFF' },
  title: { fontSize: 27, fontWeight: '700', color: '#17324D' },
  subtitle: { fontSize: 15, color: '#697987', marginTop: 5, marginBottom: 26 },
  label: { color: '#435363', fontWeight: '600', marginBottom: 5, marginTop: 10 },
  input: { borderColor: '#D5DEE7', borderWidth: 1, borderRadius: 9, backgroundColor: '#FFFFFF', paddingHorizontal: 12, paddingVertical: 11, color: '#17324D' },
  primaryButton: { backgroundColor: '#245B8F', borderRadius: 9, padding: 14, alignItems: 'center', marginTop: 20 },
  primaryButtonText: { color: '#FFFFFF', fontSize: 16, fontWeight: '700' },
  pressed: { opacity: 0.82 },
  disabled: { opacity: 0.6 },
  securityNote: { fontSize: 12, lineHeight: 18, color: '#788895', marginTop: 18 },
  header: { backgroundColor: '#17324D', paddingHorizontal: 18, paddingVertical: 15, flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  headerTitle: { color: '#FFFFFF', fontSize: 19, fontWeight: '700' },
  headerSubtitle: { color: '#C0D0DE', fontSize: 12, marginTop: 3 },
  signOutButton: { paddingHorizontal: 10, paddingVertical: 8, borderColor: '#8DA6BA', borderWidth: 1, borderRadius: 8 },
  signOutText: { color: '#FFFFFF', fontSize: 12, fontWeight: '600' },
  tabs: { flexDirection: 'row', backgroundColor: '#FFFFFF', paddingHorizontal: 4, borderBottomColor: '#DCE4EB', borderBottomWidth: 1 },
  tab: { flex: 1, alignItems: 'center', paddingVertical: 13, borderBottomWidth: 3, borderBottomColor: 'transparent' },
  activeTab: { borderBottomColor: '#245B8F' },
  tabText: { color: '#697987', fontSize: 12, fontWeight: '600' },
  activeTabText: { color: '#17324D' },
  content: { padding: 16, paddingBottom: 32 },
  sectionTitle: { fontSize: 20, color: '#17324D', fontWeight: '700', marginBottom: 5 },
  sectionHint: { fontSize: 13, lineHeight: 19, color: '#697987', marginBottom: 12 },
  reportHeading: { marginTop: 20 },
  syncRefresh: { alignSelf: 'flex-start', marginBottom: 12 },
  formInput: { marginBottom: 8 },
  formSubmit: { alignSelf: 'flex-start', marginTop: 3 },
  productPhoto: { width: '100%', height: 230, borderRadius: 12, marginTop: 10, marginBottom: 12, backgroundColor: '#E7EDF1' },
  dateRow: { flexDirection: 'row', alignItems: 'center', gap: 6, marginBottom: 10 },
  dateInput: { flex: 1, paddingHorizontal: 8, fontSize: 12 },
  smallButton: { backgroundColor: '#245B8F', borderRadius: 8, padding: 11 },
  smallButtonText: { color: '#FFFFFF', fontWeight: '700', fontSize: 12 },
  secondaryButton: { alignSelf: 'flex-start', borderColor: '#8DA6BA', borderWidth: 1, borderRadius: 8, padding: 9, marginTop: 4 },
  secondaryButtonText: { color: '#435363', fontWeight: '600', fontSize: 12 },
  metricGrid: { flexDirection: 'row', flexWrap: 'wrap', gap: 10 },
  metric: { width: '48%', minHeight: 83, backgroundColor: '#FFFFFF', borderRadius: 11, borderWidth: 1, borderColor: '#E2E8EE', padding: 13 },
  metricLabel: { color: '#697987', fontSize: 12 },
  metricValue: { color: '#17324D', fontSize: 18, fontWeight: '700', marginTop: 8 },
  record: { backgroundColor: '#FFFFFF', borderRadius: 10, borderWidth: 1, borderColor: '#E2E8EE', padding: 13, marginBottom: 9 },
  recordTop: { flexDirection: 'row', justifyContent: 'space-between', gap: 12 },
  recordTitle: { color: '#17324D', fontWeight: '700', fontSize: 15 },
  recordAmount: { color: '#17324D', fontWeight: '700', fontSize: 15 },
  recordMeta: { color: '#697987', fontSize: 12, marginTop: 5 },
  recordLine: { color: '#435363', fontSize: 13, marginTop: 7 },
  empty: { borderRadius: 11, borderStyle: 'dashed', borderWidth: 1, borderColor: '#C7D2DC', padding: 22, alignItems: 'center', marginTop: 8 },
  emptyTitle: { color: '#17324D', fontWeight: '700', fontSize: 15 },
  emptyText: { color: '#697987', textAlign: 'center', lineHeight: 19, marginTop: 6 },
  status: { color: '#435363', fontSize: 13, marginTop: 12, lineHeight: 19 },
  footer: { color: '#8795A2', fontSize: 11, lineHeight: 17, marginTop: 22 },
});
