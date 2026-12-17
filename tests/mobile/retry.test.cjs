const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const ts = require('../../mobile/node_modules/typescript');
const source = fs.readFileSync(require.resolve('../../mobile/App.tsx'), 'utf8');
const tree = ts.createSourceFile('App.tsx', source, ts.ScriptTarget.Latest, true);
function findHandler(node, name) {
  if (ts.isFunctionDeclaration(node) && node.name?.text === name) return node;
  return ts.forEachChild(node, child => findHandler(child, name));
}
async function checkStatus(product, finalStatus) {
  const id = product ? 'productCommandId' : 'stockCommandId';
  function findEffect(node) {
    if (ts.isCallExpression(node) && node.expression.getText(tree) === 'useEffect' &&
        node.arguments[1]?.getText(tree).includes(id)) return node.arguments[0];
    return ts.forEachChild(node, findEffect);
  }
  const js = ts.transpile('const effect = ' + findEffect(tree).getText(tree) + '; effect();',
    {target:ts.ScriptTarget.ES2022});
  const waiting = [], states = [], messages = [];
  let tick, stopped = false;
  const setStatus = value => states.push(value);
  const setMessage = value => messages.push(value);
  vm.runInNewContext(js, {
    [id]:'test', session:{}, apiRequest:() => new Promise(resolve => waiting.push(resolve)),
    setInterval:fn => {tick = fn; return 1;}, clearInterval:() => {stopped = true;},
    setMessage, setProductRequestMessage:setMessage,
    setStockCommandStatus:setStatus, setProductCommandStatus:setStatus
  });
  tick();
  waiting[1]({status:finalStatus, reason:'Unknown barcode'});
  await new Promise(setImmediate);
  waiting[0]({status:'pending_pc_application'});
  await new Promise(setImmediate);
  assert.deepEqual(states,[finalStatus]);
  assert.equal(stopped,true);
  if (finalStatus === 'rejected') assert.match(messages[0],/Unknown barcode/);
  if (product && finalStatus === 'applied') assert.doesNotMatch(messages[0],/synchronized its variants/);
}
async function checkReview(manual) {
  const sent = [], saved = [];
  const noop = () => {};
  const state = {
    session:{storeId:'store', server:'https://example.invalid'}, photoBase64:'photo',
    creatingProduct:false, productSubmitLock:{current:false}, pendingProductRequest:null,
    unreadablePendingRequest:false, productCommandStatus:null, lowStockThreshold:'2',
    variants:[{size:'M', colour:'', quantity:'3', cost:'99', selling:'175.50'}],
    parseRupeesToMinor:require('../../mobile/money.js').parseRupeesToMinor,
    createEventId:() => 'reviewed',
    setSuggesting:noop, setPhotoMessage:noop, setSuggestion:noop,
    setProductName:v => state.productName=v, setProductCategory:v => state.productCategory=v,
    setProductDescription:v => state.productDescription=v,
    setVariants:v => state.variants=typeof v === 'function' ? v(state.variants) : v,
    setCreatingProduct:noop, setProductRequestMessage:noop, setPendingProductRequest:noop,
    setProductCommandId:noop, setProductCommandStatus:noop,
    SecureStore:{setItemAsync:async (key,value) => saved.push(value), deleteItemAsync:async () => {}},
    fetch:async (url, options) => {
      sent.push([url,JSON.parse(options.body)]);
      if (url.endsWith('/product-image-suggestions')) {
        if (manual) throw Error('offline');
        return {ok:true,json:async () => ({suggestion:{
          product_name:'Jacket',category:'Outerwear',description:'Leather',colour:'Red',
          needs_review:false,barcode_candidate:'12345'
        }})};
      }
      return {ok:true,json:async () => ({event_id:'reviewed'})};
    }
  };
  const run = name => vm.runInNewContext(ts.transpile(findHandler(tree,name).getText(tree),
    {target:ts.ScriptTarget.ES2022}) + '\n' + name + '()',state);
  await run('requestPhotoSuggestions');
  assert.equal(sent.length,1);
  assert.equal(saved.length,0);
  assert.equal(state.variants[0].colour,manual ? '' : 'Red');
  state.setProductName('T-shirt');
  state.setProductCategory('Tops');
  state.setProductDescription('Cotton');
  state.variants[0].colour='Blue';
  await run('submitReviewedProduct');
  assert.equal(sent.length,2);
  assert.ok(sent[1][0].endsWith('/product-creation-requests'));
  const payload=sent[1][1];
  assert.deepEqual(JSON.parse(saved[0]),payload);
  assert.deepEqual(payload,{
    event_id:'reviewed',product_name:'T-shirt',category:'Tops',description:'Cotton',
    reviewed_by_admin:true,low_stock_threshold:2,occurred_utc:payload.occurred_utc,
    variants:[{size:'M',colour:'Blue',initial_quantity:3,cost_minor:9900,selling_minor:17550}]
  });
  assert.equal(saved[1],'reviewed');
}
async function check(product, status, detail, storageFails = false) {
  const name = product ? 'submitReviewedProduct' : 'submitAdjustment';
  const js = ts.transpile(findHandler(tree, name).getText(tree), {target: ts.ScriptTarget.ES2022});
  const request = {event_id: 'saved-id'};
  const removed = [], changes = [], sent = [];
  const lock = {current:false};
  const noop = () => {};
  await vm.runInNewContext(js + '\n' + name + '()', {
    session: {storeId:'store', server:'https://example.invalid'},
    creatingProduct:false, sending:false, unreadablePendingRequest:false,
    unreadablePendingStockAdjustment:false, stockCommandStatus:null,
    productSubmitLock:lock, stockSubmitLock:lock,
    pendingProductRequest:request, pendingStockAdjustment:request,
    setCreatingProduct:noop, setSending:noop, setProductRequestMessage:noop, setMessage:noop,
    setPendingProductRequest:value => changes.push(value),
    setPendingStockAdjustment:value => changes.push(value),
    SecureStore:{deleteItemAsync:async key => {
      if (storageFails) throw Error('storage unavailable');
      removed.push(key);
    }},
    fetch:async (_, options) => {
      sent.push(JSON.parse(options.body));
      if (!status) throw Error('offline');
      return {ok:false, status, json:async () => ({detail})};
    }
  });
  const clear = status === 422 && !!detail && !storageFails;
  assert.deepEqual(sent, [request]);
  assert.deepEqual(removed, clear ? [product ? 'gm.pendingProduct.store' : 'gm.pendingStock.store'] : []);
  assert.deepEqual(changes, clear ? [null] : []);
  assert.equal(lock.current,false);
}
async function checkRecovery(mode) {
  function findRestore(node) {
    if (ts.isCallExpression(node) && node.expression.getText(tree) === 'useEffect' &&
        node.arguments[1]?.getText(tree) === '[session.storeId]') return node.arguments[0];
    return ts.forEachChild(node, findRestore);
  }
  const js = ts.transpile('const effect = ' + findRestore(tree).getText(tree) + '; effect();',
    {target:ts.ScriptTarget.ES2022});
  const waits = [], values = {};
  const context = { session:{storeId:'store'}, SecureStore:{
    getItemAsync:key => new Promise((resolve,reject) => waits.push({key,resolve,reject}))
  }};
  for (const name of js.match(/set[A-Z]\w+/g)) context[name] = value => { values[name] = value; };
  const cleanup = vm.runInNewContext(js,context);
  assert.equal(waits.length,4);
  if (mode === 'leave') cleanup();
  for (const item of waits.filter(x => x.key.includes('pending'))) {
    item.resolve(mode === 'retry' ? '{"event_id":"saved"}' : mode === 'broken' ? '{}' : null);
  }
  await new Promise(setImmediate);
  assert.deepEqual(values,{});
  for (const item of waits.filter(x => x.key.includes('Command'))) {
    if (mode === 'error') item.reject(Error('storage'));
    else item.resolve(mode === 'new' ? null : 'previous');
  }
  await new Promise(setImmediate);
  for (const kind of ['Stock','Product']) {
    const ready = kind === 'Stock' ? 'setUnreadablePendingStockAdjustment' : 'setUnreadablePendingRequest';
    assert.ok(source.includes(ready + '] = useState(true)'));
    assert.equal(values[ready], ['broken','error','leave'].includes(mode) ? undefined : false);
    assert.equal(values['set'+kind+'CommandStatus'], mode === 'wait' ? 'pending_pc_application' : undefined);
    assert.equal(values['set'+kind+'CommandId'],mode === 'wait' ? 'previous' : undefined);
    const pending = values[kind === 'Stock' ? 'setPendingStockAdjustment' : 'setPendingProductRequest'];
    assert.equal(pending?.event_id,mode === 'retry' ? 'saved' : undefined);
  }
}
(async () => {
  for (const mode of ['new','wait','retry','broken','error','leave']) await checkRecovery(mode);
  console.log('PASS: delayed secure storage, prior commands, retries, invalid data, read failures and unmount');
  for (const product of [true,false]) {
    await checkStatus(product,'applied');
    await checkStatus(product,'rejected');
  }
  console.log('PASS: delayed polls preserve final product and stock outcomes');
  await checkReview(false);
  await checkReview(true);
  console.log('PASS: corrected AI suggestion and manual fallback after provider failure');
  for (const product of [true,false]) {
    await check(product,422,[{msg:'invalid'}]);
    await check(product,422,'invalid');
    await check(product,422,'invalid',true);
    await check(product,422,null);
    await check(product,503,'unavailable');
    await check(product,0);
  }
  console.log('PASS: 12 saved product and stock request retry cases');
})();
