const limits = { textChars: 16000, imageBytes: 4 * 1024 * 1024 };
export function boundedResult(result) {
  if (!result || !Array.isArray(result.content)) return result;
  const content = [];
  let textBudget = limits.textChars;
  let imageBudget = limits.imageBytes;
  let omitted = false;
  let images = 0;
  for (const block of result.content) {
    if (block?.type === 'text' && typeof block.text === 'string') {
      if (textBudget > 0) {
        const value = result.isError ? block.text.split(/\n\s+at /u, 1)[0] : block.text;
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
