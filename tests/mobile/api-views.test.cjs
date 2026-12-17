// Read synthetic API responses on stdin. Evaluate the actual JSX with native
// controls represented by host names. No storage, camera or network effects run.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const React = require('../../mobile/node_modules/react');
const ts = require('../../mobile/node_modules/typescript');
const data = JSON.parse(fs.readFileSync(0, 'utf8'));
const source = fs.readFileSync(require.resolve('../../mobile/App.tsx'), 'utf8');
const tree = ts.createSourceFile('App.tsx', source, ts.ScriptTarget.Latest, true);
const functions = tree.statements.filter(node =>
  ts.isFunctionDeclaration(node) && node.name.text !== 'App'
).map(node => node.getText(tree)).join('\n');
const js = ts.transpileModule(functions, {
  fileName:'Views.tsx', compilerOptions:{jsx:ts.JsxEmit.React, target:ts.ScriptTarget.ES2022}
}).outputText;
const context = vm.createContext({
  React, ...require('../../mobile/money.js'), styles:{},
  useState:value => [typeof value === 'function' ? value() : value, () => {}],
  useRef:current => ({current}), useEffect:() => {},
});
for (const name of ['View','Text','TextInput','Pressable','Image','FlatList','ActivityIndicator']) {
  context[name] = name;
}
vm.runInContext(js, context);
function text(node) {
  if (node == null || typeof node === 'boolean') return '';
  if (Array.isArray(node)) return node.map(text).join('');
  if (!React.isValidElement(node)) return String(node);
  if (typeof node.type === 'function') return text(node.type(node.props));
  if (node.type === 'FlatList') {
    const keys = node.props.data.map(node.props.keyExtractor);
    assert.ok(keys.every(Boolean) && new Set(keys).size === keys.length);
    return node.props.data.map((item,index) => text(node.props.renderItem({item,index}))).join('');
  }
  return text(node.props.children) + (node.type === 'Text' ? '\n' : '');
}
function check(name, props, expected) {
  const output = text(context[name]({...props, ...data.range}));
  assert.doesNotMatch(output, /undefined|Invalid Date|NaN|\[object Object\]/);
  for (const part of expected) assert.ok(output.includes(part), name + ' missing ' + part + '\n' + output);
}
if (data.empty) {
  check('EmployeeView', {data:data.employees}, ['No employee or attendance']);
  check('ExpenseView', {data:data.expenses}, ['No expenses']);
  check('DashboardView', {dashboard:data.dashboard}, ['₹0.00','Bills']);
  check('SalesView', data.sales, ['No sale events']);
  check('InventoryView', {...data.inventory,session:{}}, ['No inventory snapshots']);
  check('ReportsView', {data:data.reports}, ['No synced sales','No low-stock variants']);
  check('SyncStatusView', {data:data['sync-status']}, ['No events received']);
  console.log('PASS: seven mobile views before first sync');
  return;
}
check('EmployeeView', {data:data.employees}, [
  'Asha Employee','EMP-001','Inactive','HalfDay','AdvanceRepayment · ₹0.01',
  'SalaryPayment · ₹10,000.00','SalaryPayment · ₹20,000.00','LoanDisbursement · ₹5,000.00'
]);
check('ExpenseView', {data:data.expenses}, ['Utilities','Electric bill','₹3.50','Salaries','₹20,000.00']);
check('DashboardView', {dashboard:data.dashboard}, ['₹55.00','₹30.00','₹30003.50','Unavailable']);
check('SalesView', data.sales, ['Report Tee','Unknown Cost','₹50.00','₹5.00']);
check('InventoryView', {...data.inventory,session:{}}, ['Report Tee','On hand','Unknown Cost']);
check('ReportsView', {data:data.reports}, ['Report Tee','Tops','₹25.00','Cost not recorded']);
check('SyncStatusView', {data:data['sync-status']}, ['employee transaction','attendance','expense']);
console.log('PASS: seven mobile views rendered replayed desktop records');
