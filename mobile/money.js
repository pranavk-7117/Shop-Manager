function parseRupeesToMinor(value) {
  if (typeof value !== 'string') return null;
  const match = /^\s*(\d+)(?:\.(\d{1,2}))?\s*$/.exec(value);
  if (!match) return null;

  const wholeText = match[1].replace(/^0+(?=\d)/, '');
  // At most 14 whole digits can fit in the safe integer range of minor units.
  if (wholeText.length > 14) return null;
  const whole = Number(wholeText);
  const fraction = Number((match[2] || '').padEnd(2, '0'));
  const minor = whole * 100 + fraction;
  return Number.isSafeInteger(minor) ? minor : null;
}

function formatMinorUnits(value) {
  let text;
  if (typeof value === 'number') {
    if (!Number.isSafeInteger(value) || value < 0) return null;
    text = String(value);
  } else if (typeof value === 'string' && /^\d+$/.test(value)) {
    text = value;
  } else {
    return null;
  }

  text = text.replace(/^0+(?=\d)/, '').padStart(3, '0');
  const whole = text.slice(0, -2).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  return `${whole}.${text.slice(-2)}`;
}

module.exports = { parseRupeesToMinor, formatMinorUnits };
