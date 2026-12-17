const assert = require('node:assert/strict');
const { formatMinorUnits, parseRupeesToMinor } = require('../../mobile/money.js');

assert.equal(parseRupeesToMinor('0'), 0);
assert.equal(parseRupeesToMinor('12'), 1200);
assert.equal(parseRupeesToMinor('12.3'), 1230);
assert.equal(parseRupeesToMinor('0.01'), 1);
assert.equal(parseRupeesToMinor('001.20'), 120);
assert.equal(parseRupeesToMinor('90071992547409.91'), Number.MAX_SAFE_INTEGER);
assert.equal(parseRupeesToMinor('90071992547409.92'), null);
assert.equal(parseRupeesToMinor('1.234'), null);
assert.equal(parseRupeesToMinor('1e3'), null);
assert.equal(parseRupeesToMinor('-1'), null);

assert.equal(formatMinorUnits(0), '0.00');
assert.equal(formatMinorUnits(1), '0.01');
assert.equal(formatMinorUnits(120), '1.20');
assert.equal(formatMinorUnits('00012345'), '123.45');
assert.equal(formatMinorUnits(99999999999), '999,999,999.99');
assert.equal(formatMinorUnits(Number.MAX_SAFE_INTEGER), '90,071,992,547,409.91');
assert.equal(formatMinorUnits(1.5), null);
assert.equal(formatMinorUnits(-1), null);
assert.equal(formatMinorUnits(Number.MAX_SAFE_INTEGER + 1), null);
assert.equal(formatMinorUnits('1.2'), null);
assert.equal(formatMinorUnits(null), null);

process.stdout.write('PASS: mobile rupee parsing and integer minor-unit formatting preserve exact cents and reject invalid or unsafe values.\n');
