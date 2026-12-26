// SPDX-License-Identifier: GPL-3.0-or-later
// Báo lỗi nếu còn câu tiếng Việt chưa có bản tiếng Anh trong web/en.js.  node scripts/i18n.mjs
import fs from 'node:fs';
const root = new URL('../', import.meta.url);
const read = (f) => fs.readFileSync(new URL(f, root), 'utf8');
const window = {}; new Function('window', read('web/en.js'))(window);
const need = new Set([...read('web/app.js').matchAll(/\bt\('((?:[^'\\]|\\.)*)'/g)].map((m) => m[1]));
const viet = /[à-ỹđ]/i;
for (const f of ['Guard', 'Junk', 'Scanner', 'Index', 'Windows', 'Update', 'Media', 'Native', 'Move', 'Bridge'])
  for (const m of read(`src/${f}.cs`).replace(/^\s*\/\/.*$/gm, '').matchAll(/"((?:[^"\\\n]|\\.)*)"/g)) if (viet.test(m[1])) need.add(m[1]);
const skip = new Set([': bỏ qua vì ', ' đang chạy', ': bỏ qua vì không còn bản nào được giữ lại', 'Không mở được ', 'Có lỗi: ']);
const miss = [...need].filter((k) => !skip.has(k) && !(k in window.EN));
console.log(`Câu: ${need.size}, thiếu bản tiếng Anh: ${miss.length}`);
if (miss.length) { console.log(miss.join('\n')); process.exit(1); }
