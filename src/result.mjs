const limits = { textChars: 16000, imageBytes: 4 * 1024 * 1024 };
const DOC_VALUE_THRESHOLD = 240;
const DOC_VALUE_KEEP = 160;
const DOC_LINE_PREFIX = /^\s*- \[\d+(?:\/\d+)*\] Document(?= )/u;

function findJsonStringEnd(line, openQuoteIndex) {
  let escaped = false;
  for (let i = openQuoteIndex + 1; i < line.length; i++) {
    const ch = line[i];
    if (escaped) {
      escaped = false;
      continue;
    }
    if (ch === '\\') {
      escaped = true;
      continue;
    }
    if (ch === '"') return i;
  }
  return -1;
}

function compactDocumentLine(line) {
  const prefixMatch = DOC_LINE_PREFIX.exec(line);
  if (!prefixMatch) return line;
  let i = prefixMatch[0].length;
  let hasReadOnlyValue = false;
  let valueWritableCount = 0;
  let eqQuoteIndex = -1;

  while (i < line.length) {
    const ch = line[i];
    if (ch === '"') {
      const end = findJsonStringEnd(line, i);
      if (end < 0) return line;
      i = end + 1;
      continue;
    }
    if (line.startsWith(' valueWritable=', i)) {
      valueWritableCount++;
      if (line.startsWith(' valueWritable=false', i)
        && (i + 20 === line.length || line[i + 20] === ' ')) {
        hasReadOnlyValue = true;
        i += 20;
        continue;
      }
      return line;
    }
    if (line.startsWith(' = "', i)) {
      eqQuoteIndex = i + 3;
      break;
    }
    i++;
  }

  if (!hasReadOnlyValue || valueWritableCount !== 1 || eqQuoteIndex < 0) return line;
  const closeQuoteIndex = findJsonStringEnd(line, eqQuoteIndex);
  if (closeQuoteIndex < 0) return line;

  let decoded;
  try {
    decoded = JSON.parse(line.slice(eqQuoteIndex, closeQuoteIndex + 1));
  } catch {
    return line;
  }
  if (typeof decoded !== 'string') return line;
  if (decoded.length <= DOC_VALUE_THRESHOLD) return line;

  let totalCodePoints = 0;
  let keepEndIndex = decoded.length;
  for (let pos = 0; pos < decoded.length;) {
    const cp = decoded.codePointAt(pos);
    pos += cp > 0xFFFF ? 2 : 1;
    totalCodePoints++;
    if (totalCodePoints === DOC_VALUE_KEEP) keepEndIndex = pos;
  }
  if (totalCodePoints <= DOC_VALUE_THRESHOLD) return line;

  const omitted = totalCodePoints - DOC_VALUE_KEEP;
  const compactValue = `${decoded.slice(0, keepEndIndex)}... [truncated ${omitted} chars]`;
  return line.slice(0, eqQuoteIndex) + JSON.stringify(compactValue) + line.slice(closeQuoteIndex + 1);
}

export function compactAccessibilityText(text) {
  if (typeof text !== 'string' || !text.includes('] Document')) return text;
  const lines = text.split('\n');
  let changed = false;
  for (let i = 0; i < lines.length; i++) {
    const next = compactDocumentLine(lines[i]);
    if (next !== lines[i]) {
      lines[i] = next;
      changed = true;
    }
  }
  return changed ? lines.join('\n') : text;
}

export function boundedResult(result, options = {}) {
  if (!result || !Array.isArray(result.content)) return result;
  const compactA11y = Boolean(options?.compactA11y) && !result.isError;
  const content = [];
  let textBudget = limits.textChars;
  let imageBudget = limits.imageBytes;
  let omitted = false;
  let images = 0;
  for (const block of result.content) {
    if (block?.type === 'text' && typeof block.text === 'string') {
      if (textBudget > 0) {
        const raw = result.isError ? block.text.split(/\n\s+at /u, 1)[0] : block.text;
        const value = compactA11y ? compactAccessibilityText(raw) : raw;
        const clipped = value.slice(0, textBudget).replace(/[\uD800-\uDBFF]$/u, '');
        content.push({ type: 'text', text: clipped });
        textBudget -= clipped.length;
        omitted ||= clipped.length < value.length;
      } else omitted = true;
    } else if (block?.type === 'image' && typeof block.data === 'string'
      && ['image/png', 'image/jpeg', 'image/webp'].includes(block.mimeType)) {
      const bytes = Buffer.byteLength(block.data, 'base64');
      if (images < 2 && bytes <= imageBudget) {
        content.push({ type: 'image', data: block.data, mimeType: block.mimeType });
        imageBudget -= bytes;
        images++;
      } else omitted = true;
    } else omitted = true;
  }
  if (omitted) content.push({ type: 'text', text: 'Output limit reached. Narrow the observation. Do not use coordinates from an omitted image.' });
  return result.isError ? { content, isError: true } : { content };
}
