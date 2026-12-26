// SPDX-License-Identifier: GPL-3.0-or-later
// Giao diện HOLO Clean. Khóa dịch là câu tiếng Việt gốc: t('...'), bản tiếng Anh ở en.js.
'use strict';
const S = {
  page: 'home', drives: [], settings: { Lang: 'vi' }, summary: null, junk: null, junkSel: new Set(), lists: {}, sel: new Set(),
  busy: null, bg: null, up: null, upBusy: false, more: false, menu: false, path: '', folder: null, q: '', shown: 200, sort: localStorage.getItem('cl.sort') || 'size',
};
const $ = (q) => document.querySelector(q);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const t = (k, p) => {
  let s = S.settings.Lang === 'en' ? (window.EN[k] ?? k) : k;
  for (const n in p) s = s.replaceAll(`{${n}}`, p[n]);
  return s;
};
const size = (b) => {
  if (b < 1024) return `${Math.max(0, b)} B`;
  let i = 0; do { b /= 1024; i++; } while (b >= 1024 && i < 4);
  return `${b >= 100 || i === 1 ? Math.round(b) : b.toFixed(1)} ${['KB', 'MB', 'GB', 'TB'][i - 1]}`;
};
const num = (n) => Number(n).toLocaleString(S.settings.Lang === 'en' ? 'en-US' : 'vi-VN');
const date = (ms) => (ms ? new Date(ms).toLocaleDateString(S.settings.Lang === 'en' ? 'en-GB' : 'vi-VN') : '');
const stamp = (ms) => new Date(ms).toLocaleString(S.settings.Lang === 'en' ? 'en-GB' : 'vi-VN', { dateStyle: 'short', timeStyle: 'short' });
const icon = (n) => `<img src="icons/${n}.png" alt="">`;

/* ---------- gọi lõi ---------- */
let seq = 0; const waits = new Map();
const post = (method, args) => window.chrome.webview.postMessage({ method, args });
const call = (method, args) => new Promise((ok, no) => { const id = ++seq; waits.set(id, [ok, no]); window.chrome.webview.postMessage({ id, method, args }); });
window.chrome.webview.addEventListener('message', ({ data: m }) => {
  if (m.ev === 'progress') { if (m.slot === 'update') drawUp(m.data); else if (S.busy && S.busy.slot === m.slot) { S.busy.p = m.data; drawBusy(); } else if (S.bg && m.slot === 'index') { S.bg.p = m.data; drawBg(); } return; }
  const w = waits.get(m.id); if (!w) return; waits.delete(m.id);
  if (m.ok) w[0](m.data); else w[1](new Error(m.error));
});
const reason = (s) => {
  const b = s.match(/^(.*): bỏ qua vì (.*) đang chạy$/);
  if (b) return `${t(b[1])}: ${t('Hãy đóng {n} trước', { n: b[2] })}`;
  const i = s.lastIndexOf(': '); return i < 0 ? t(s) : `${t(s.slice(0, i))}: ${t(s.slice(i + 2))}`; };
function toast(msg, err) {
  const d = document.createElement('div'); d.className = `toast${err ? ' err' : ''}`; d.textContent = msg;
  $('#toasts').append(d); setTimeout(() => d.remove(), err ? 7000 : 4000);
}
async function guard(fn) { try { return await fn(); } catch (e) { toast(t(e.message), true); return undefined; } }
// Việc người dùng đang chờ. slot 'index' dùng chung kết quả quét nên phải nhường nhau với việc chạy nền
async function job(title, slot, fn, page = S.page) {
  if (S.busy) { toast(t('Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  if (slot === 'index' && S.bg?.kind === 'scan') { toast(t('Đang quét ổ đĩa, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  S.busy = { title, slot, page, p: null };
  const paused = slot === 'index' && S.bg; // đang đo nền: tạm dừng rồi đo tiếp sau
  if (paused) { paused.quiet = true; post('cancel', { slot: 'index' }); await paused.done; }
  draw();
  try { return await guard(fn); } finally { S.busy = null; draw(); if (paused) setTimeout(measure); }
}
// Việc chạy nền: quét và đo thư mục tự sinh. Các trang vẫn dùng được bình thường
async function background(kind, method) {
  if (S.bg || S.busy?.slot === 'index') { toast(t('Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  let end; const me = S.bg = { kind, p: null, done: new Promise((ok) => { end = ok; }) };
  draw();
  const r = await guard(() => call(method));
  S.bg = null; if (r) S.summary = r;
  end(); if (!me.quiet) draw();
  return r;
}

/* ---------- khung ---------- */
const NAV = () => [
  ['home', 'n-home', t('Trang chủ')], ['junk', 'n-junk', t('Dọn dẹp rác'), S.junk && junkTotal() ? size(junkTotal()) : ''],
  ['analyze', 'n-disk', t('Phân tích dung lượng')], ['dup', 'n-dup', t('Tệp trùng lặp'), S.summary?.dup > 0 ? size(S.summary.dup) : ''],
  ['large', 'n-large', t('Tệp dung lượng lớn')], ['old', 'n-old', t('Tệp lâu không dùng')],
  ['apps', 'n-apps', t('Gỡ cài đặt ứng dụng')], ['startup', 'n-startup', t('Quản lý khởi động')], ['dev', 'n-dev', t('Dọn dẹp cho lập trình')],
];
const MORE = () => [['ai', t('Dữ liệu AI')], ['empty', t('Thư mục rỗng')], ['history', t('Lịch sử dọn dẹp')], ['tools', t('Công cụ Windows')]];

function draw() {
  const scroll = $('.page')?.scrollTop ?? 0, same = draw.last === S.page; draw.last = S.page;
  const focus = document.activeElement?.id;
  $('#app').innerHTML = `<div class="resize-top" data-win="top"></div><aside>
    <div class="brand" data-win="drag">${icon('app')}<div><b>HOLO <i>Clean</i></b><span>${t('Dọn đúng chỗ, xóa đúng thứ.')}</span></div></div>
    <nav>${NAV().map(([id, ic, name, badge]) => `<button data-go="${id}" class="${S.page === id ? 'on' : ''}">${icon(ic)}<span>${name}</span>${badge ? `<em>${badge}</em>` : ''}</button>`).join('')}
      <button data-act="more" aria-expanded="${S.more}">${icon('n-more')}<span>${t('Công cụ khác')}</span><i class="chev ${S.more ? 'up' : ''}"></i></button>
      ${S.more ? MORE().map(([id, name]) => `<button data-go="${id}" class="sub ${S.page === id ? 'on' : ''}"><span>${name}</span></button>`).join('') : ''}</nav>
    ${S.bg ? `<div class="bgbox"><b>${bgTitle()}</b><span class="bgp">&nbsp;</span><div class="track ind"><i></i></div><button class="link" data-act="bgCancel">${t('Dừng')}</button></div>` : ''}
    <div class="free">${icon('crown')}<div><b>HOLO Clean</b><span>${t('Miễn phí, không quảng cáo')}</span><button class="link" id="ver" data-act="checkUpdate" title="${t('Kiểm tra bản mới')}">${t('Phiên bản {v}', { v: esc(S.version || '') })}</button></div></div></aside>
  <main><div class="bar" data-win="drag"><button class="set" data-go="settings">${icon('n-settings')}${t('Cài đặt')}</button>
    <button class="win" data-win="min" aria-label="${t('Thu nhỏ')}"><svg viewBox="0 0 16 16"><path d="M1 8h14"/></svg></button>
    <button class="win" data-win="max" aria-label="${t('Phóng to')}"><svg viewBox="0 0 16 16"><rect x="1.5" y="1.5" width="13" height="13" rx="1"/></svg></button>
    <button class="win x" data-win="close" aria-label="${t('Đóng')}"><svg viewBox="0 0 16 16"><path d="M1.5 1.5l13 13m0-13l-13 13"/></svg></button></div>
  ${upBar()}<div class="page">${S.busy && S.busy.page === S.page ? busyView() : PAGES[S.page]()}</div></main>`;
  drawBg();
  if (same) $('.page').scrollTop = scroll;
  if (focus) { const f = document.getElementById(focus); if (f) { f.focus(); if (f.type === 'search') f.setSelectionRange(f.value.length, f.value.length); } }
}
// Dải báo bản mới, ẩn được riêng từng phiên bản
const upBar = () => (!S.up?.newer || (S.up.latest === localStorage.getItem('cl.hideup') && !S.upBusy) ? '' : `<div class="upd" role="status"><span>${S.upBusy ? `${t('Đang tải bản {v}', { v: esc(S.up.latest) })} <span id="upp"></span>` : t('Có phiên bản mới {v}.', { v: esc(S.up.latest) })}</span>
    ${S.upBusy ? `<button class="btn sm" data-act="upCancel">${t('Dừng')}</button>` : `<button class="btn sm" data-tool="release">${S.up.canInstall ? t('Xem có gì mới') : t('Xem và tải về')}</button>${S.up.canInstall ? `<button class="btn sm pri" data-act="update">${t('Cập nhật ngay')}</button>` : ''}<button class="btn sm" data-act="upHide" aria-label="${t('Ẩn thông báo phiên bản này')}" title="${t('Ẩn thông báo phiên bản này')}">✕</button>`}</div>`);
const drawUp = (p) => { const el = $('#upp'); if (el) el.textContent = `${size(p.done)} / ${size(p.total)}`; };
const bgTitle = () => (S.bg.kind === 'scan' ? t('Đang quét ổ đĩa...') : t('Đang đo thư mục tự sinh...'));
function drawBg() {
  const p = S.bg?.p; if (!p) return;
  document.querySelectorAll('.bgp').forEach((el) => { el.textContent = `${num(p.files)} ${t('tệp')}, ${size(p.bytes)}`; el.title = p.path || ''; });
}
const busyView = () => `<div class="card busy"><h2>${S.busy.title}</h2><p id="bp">&nbsp;</p><div class="track ind" id="bt"><i></i></div><button class="btn" data-act="cancel">${t('Dừng')}</button></div>`;
function drawBusy() {
  const el = $('#bp'), p = S.busy?.p; if (!el || !p) return;
  if (p.total) {
    el.textContent = `${size(p.done)} / ${size(p.total)}  ${p.path}`;
    $('#bt').className = 'track'; $('#bt i').style.width = `${Math.min(100, (p.done / p.total) * 100)}%`;
  } else el.textContent = `${num(p.files)} ${t('tệp')}, ${size(p.bytes)}${p.path ? `  ${p.path}` : p.stage ? `  ${t(p.stage)}` : ''}`;
}
const head = (ic, title, lead, acts = '') => `<div class="hd">${icon(ic)}<div><h1>${title}</h1><p class="lead">${lead}</p></div><div class="acts">${acts}</div></div>`;
const blank = (ic, title, text, btn = '') => `<div class="card empty">${icon(ic)}<h2>${title}</h2><p>${text}</p>${btn}</div>`;

/* ---------- trang ---------- */
const junkTotal = () => (S.junk || []).filter((c) => (c.group === 'system' || c.group === 'browser') && c.on && !c.busy).reduce((a, c) => a + c.size, 0);
const needScan = (ic, title, lead) => head(ic, title, lead) + (S.bg?.kind === 'scan' ? `<div class="card busy"><h2>${bgTitle()}</h2><p class="bgp">&nbsp;</p><div class="track ind"><i></i></div><p>${t('Bạn có thể dùng các mục khác trong lúc chờ.')}</p><button class="btn" data-act="bgCancel">${t('Dừng')}</button></div>` : blank('eco', t('Cần quét ổ đĩa trước'), t('Chỉ đọc tên và dung lượng file, không thay đổi gì. Một lần quét dùng chung cho mọi mục, thường mất từ vài chục giây đến vài phút.'), `<button class="btn pri" data-act="scan">${t('Quét ổ đĩa')}</button>`));
const scanBtn = () => (S.bg?.kind === 'scan' ? '' : `<button class="btn" data-act="scan">${t('Quét lại')}</button>`);
const stale = () => (S.summary?.stale ? `<div class="note">${icon('history')}<span>${t('Kết quả lúc {n}, chỉ để xem. Quét lại xong mới xóa được.', { n: stamp(S.summary.time) })} ${S.bg?.kind === 'scan' ? t('Đang quét lại...') : ''}</span>${S.bg ? '' : `<button class="btn sm" data-act="scan">${t('Quét lại')}</button>`}</div>` : '');
const bar = (p, c = '') => `<div class="track"><i class="${c}" style="width:${Math.min(100, p)}%"></i></div>`;

const PAGES = {
  home() {
    const d = S.drives.find((x) => x.system) || S.drives[0], s = S.summary, jt = junkTotal();
    if (!d) return '';
    const used = d.total - d.free, pct = (used / d.total) * 100, C = 2 * Math.PI * 88;
    const max = s?.top?.[0]?.size || 1;
    const tiles = [
      ['junk', 'junk', t('Dọn dẹp rác'), S.junk ? t('Giải phóng {n}', { n: size(jt) }) : t('Đang tính...')],
      ['analyze', 'disk', t('Phân tích dung lượng'), ''],
      ['dup', 'dup', t('Tệp trùng lặp'), s?.dup > 0 ? size(s.dup) : ''],
      ['large', 'large', t('Tệp lớn'), `≥ ${S.settings.LargeMb} MB`],
      ['old', 'old', t('Tệp cũ'), `> ${S.settings.OldMonths} ${t('tháng')}`],
      ['dev', 'dev', t('Dọn cho lập trình'), ''],
    ];
    return `<h1>${t('Xin chào {n}!', { n: esc(S.settings.Name || S.user) })}</h1>
    <p class="lead">${!S.junk ? t('Đang tính dung lượng có thể dọn...') : jt ? t('Phát hiện có {n} dữ liệu có thể dọn dẹp, giúp giải phóng dung lượng máy tính.', { n: size(jt) }) : t('Máy của bạn đang gọn gàng, không có rác đáng kể.')}</p>
    <div class="hero"><div class="ring"><svg viewBox="0 0 206 206"><defs><linearGradient id="g" x1="1" y1="0" x2="0" y2="1"><stop stop-color="var(--accent)"/><stop offset="1" stop-color="var(--accent2)"/></linearGradient></defs>
      <circle cx="103" cy="103" r="88" stroke="var(--track)"/><circle cx="103" cy="103" r="88" stroke="url(#g)" stroke-linecap="round" stroke-dasharray="${(C * pct) / 100} ${C}"/></svg>
      <div><strong>${esc(d.name.slice(0, 2))}</strong><b>${size(d.free)}</b><span>${t('trống')} / ${size(d.total)}</span></div></div>
    <div><div class="legend"><i></i><span>${t('Đã sử dụng')}</span><span><b>${size(used)}</b> (${pct.toFixed(1)}%)</span><i class="f"></i><span>${t('Còn trống')}</span><span><b>${size(d.free)}</b> (${(100 - pct).toFixed(1)}%)</span></div>
      <div class="split"><button data-act="cleanNow" ${jt && !S.busy ? '' : 'disabled'}>${icon('broom')}${t('Dọn dẹp ngay')}${jt ? ` (${size(jt)})` : ''}</button><button data-act="menu" aria-label="${t('Tùy chọn dọn')}"><i class="chev"></i></button>
      ${S.menu ? `<div class="menu"><button data-go="junk">${t('Chọn từng mục để dọn')}</button><button data-act="junkScan">${t('Tính lại dung lượng rác')}</button><button data-act="scan">${t('Quét toàn bộ ổ đĩa')}</button></div>` : ''}</div></div>
    <div class="art"><img class="l" src="icons/hero.png" alt=""><img class="c" src="icons/check.png" alt=""></div></div>
    <div class="tiles">${tiles.map(([go, ic, n, sub]) => `<button class="card" data-go="${go}">${icon(ic)}<b>${n}</b>${sub ? `<span>${sub}</span>` : ''}</button>`).join('')}</div>
    <div class="two"><div class="card"><div class="hdr"><h2>${t('Dung lượng ổ đĩa')}</h2></div>${S.drives.map((x, i) => {
      const p = ((x.total - x.free) / x.total) * 100;
      return `<div class="drive">${icon('drive')}<div><b>${t('Ổ')} ${esc(x.name.slice(0, 2))}${x.label ? ` (${esc(x.label)})` : ''}</b><small>${size(x.total - x.free)} / ${size(x.total)}</small>${bar(p, p > 90 ? 'r' : ['', 'g', 'v'][i % 3])}</div><em>${p.toFixed(1)}%</em></div>`;
    }).join('')}</div>
    <div class="card"><div class="hdr"><h2>${t('Top thư mục chiếm dung lượng')}</h2>${s ? `<button class="link" data-go="analyze">${t('Xem chi tiết')} →</button>` : ''}</div>
    ${s ? `${s.top.slice(0, 5).map((x) => `<button class="top" data-folder="${esc(x.path)}">${icon('folder')}<span title="${esc(x.path)}">${esc(x.path)}</span><em>${size(x.size)}</em><i class="t" style="width:${(x.size / max) * 100}%"></i><i class="chev right"></i></button>`).join('')}<p class="lead" style="font-size:13px;margin-top:9px">${t('Quét lúc {n}', { n: stamp(s.time) })}</p>`
      : `<div class="empty" style="padding:22px"><p>${t('Quét ổ đĩa để biết thư mục nào đang chiếm chỗ nhiều nhất.')}</p><button class="btn pri" data-act="scan">${t('Quét ổ đĩa')}</button></div>`}</div></div>`;
  },

  junk: () => junkPage(['system', 'browser'], 'junk', t('Dọn dẹp rác'), t('File tạm và cache, ứng dụng tự tạo lại được. Xóa thẳng, không qua Thùng rác.')),
  ai: () => junkPage(['ai'], 'ai', t('Dữ liệu AI'), t('Model AI đã tải về máy. Không mục nào được tích sẵn vì tải lại rất lâu.')),

  analyze() {
    const lead = t('Bấm vào thư mục để xem bên trong.');
    if (!S.summary?.live || !S.folder) return needScan('disk', t('Phân tích dung lượng'), lead);
    const f = S.folder, max = Math.max(1, f.files[0]?.size || 0, ...f.kids.map((k) => k.size));
    const parts = f.path ? f.path.replace(/\\$/, '').split('\\') : [];
    return head('disk', t('Phân tích dung lượng'), lead, scanBtn()) + stale() +
      `<div class="crumb"><button data-folder="">${t('Máy này')}</button>${parts.map((p, i) => `<i class="chev right"></i><button data-folder="${esc(i ? parts.slice(0, i + 1).join('\\') : `${p}\\`)}">${esc(p)}</button>`).join('')}<span class="tag">${size(f.size)}</span><small>${t('Dung lượng thật trên đĩa')}</small></div>
      ${S.summary.devPending ? `<div class="note">${icon('warn')}<span>${t('Còn {n} thư mục tự sinh trong dự án (node_modules, vendor, build) chưa đo, nên số liệu chưa đủ.', { n: num(S.summary.devPending) })}</span>${S.bg || S.summary.stale ? '' : `<button class="btn sm" data-act="devMeasure">${t('Đo tiếp')}</button>`}</div>` : ''}
      ${f.unread ? `<div class="note">${icon('warn')}<span>${t('Một số thư mục hệ thống không đọc được nên số đo có thể thấp hơn thực tế.')}</span></div>` : ''}
      <div class="card">${f.kids.map((k) => `<div class="an">${icon(f.path ? 'folder' : 'drive')}<button class="p" style="text-align:left" data-folder="${esc(k.path)}" title="${esc(k.path)}">${esc(k.name)}${k.pending ? ` <span class="tag w">${t('Chưa đo hết')}</span>` : ''}</button>${bar((k.size / max) * 100)}<em>${size(k.size)}</em>${openBtn(k.path)}</div>`).join('')}
      ${f.files.map((k) => `<div class="an">${icon('n-large')}<span class="p">${esc(k.name)}</span>${bar((k.size / max) * 100, 'v')}<em>${size(k.size)}</em>${openBtn(`${f.path.replace(/\\$/, '')}\\${k.name}`)}</div>`).join('')}
      ${(f.gaps || []).map((g) => `<div class="an">${icon('lock')}<span class="p" title="${t('Thư mục không có quyền đọc, điểm khôi phục hệ thống và dữ liệu riêng của Windows.')}">${esc(g.name.slice(0, 2))} ${t('Windows giữ hoặc không đọc được')}</span>${bar((g.size / max) * 100, 'n')}<em>${size(g.size)}</em><span></span></div>`).join('')}
      ${f.kids.length + f.files.length ? '' : `<div class="empty"><p>${f.generated ? t('Thư mục tự sinh của dự án, không hiện chi tiết bên trong.') : t('Thư mục trống')}</p></div>`}</div>`;
  },

  dup() {
    const title = t('Tệp trùng lặp'), lead = t('So nội dung thật bằng SHA-256, không chỉ so tên. Luôn giữ lại ít nhất một bản. Bỏ qua dự án lập trình và dữ liệu ứng dụng.');
    if (!S.summary?.live) return needScan('dup', title, lead);
    const L = S.lists.dup, start = `<button class="btn ${L ? '' : 'pri'}" data-act="dupScan" ${S.summary.stale || S.bg?.kind === 'scan' ? 'disabled' : ''}>${L ? t('Tìm lại') : t('Tìm tệp trùng lặp')}</button>`;
    if (!L) return head('dup', title, lead) + stale() + blank('dup', t('Sẵn sàng so sánh'), t('Đọc nội dung các file có cùng dung lượng, từ {n} MB trở lên. Nhiều video lớn thì sẽ lâu, bạn có thể dừng bất cứ lúc nào.', { n: S.settings.DupMb }), start);
    if (!L.rows.length) return head('dup', title, lead, start) + blank('check', t('Không có tệp trùng lặp'), '');
    const by = new Map(); L.rows.forEach((g) => g.files.forEach((f) => by.set(f.id, g.size)));
    return head('dup', title, lead, `<button class="btn" data-act="dupKeepNew">${t('Chọn bản thừa, giữ bản mới nhất')}</button><button class="btn" data-act="none">${t('Bỏ chọn')}</button>${start}`) +
      `<p class="lead" style="margin-bottom:12px">${t('{n} nhóm, có thể giải phóng {s}', { n: num(L.total), s: size(L.bytes) })}</p>` +
      L.rows.slice(0, S.shown).map((g) => {
        const left = g.files.filter((f) => !S.sel.has(f.id)).length;
        return `<div class="card sec">${g.files.map((f) => { const on = S.sel.has(f.id); return row(f, g.size, on, !on && left <= 1 ? t('Bản giữ lại') : ''); }).join('')}</div>`;
      }).join('') + more(L.rows.length) + foot('dup', by);
  },

  large: () => filePage('large', t('Tệp dung lượng lớn'), t('Các tệp từ {n} MB trở lên, lớn nhất trước. Mục có nhãn khóa chỉ để xem.', { n: S.settings.LargeMb }), t('Sửa')),
  old: () => filePage('old', t('Tệp lâu không dùng'), t('Tệp từ 10 MB không được sửa hay mở trong hơn {n} tháng. Windows có thể không ghi đủ lần mở gần nhất, hãy xem kỹ trước khi xóa.', { n: S.settings.OldMonths }), t('Dùng gần nhất')),
  empty: () => filePage('empty', t('Thư mục rỗng'), t('Không chiếm dung lượng, chỉ làm rối mắt. Bỏ qua thư mục trong dự án lập trình.'), ''),

  dev() {
    const L = S.lists.dev, title = t('Dọn dẹp cho lập trình');
    let html = junkPage(['dev'], 'dev', title, t('Cache công cụ và thư mục tự sinh trong dự án. Không mục nào được tích sẵn.'));
    html = html.replace('<!--foot-->', '');
    if (!S.summary?.live) return `${html}<div class="sec"><h2>${t('Trong các dự án')}</h2><div class="card empty" style="padding:26px"><p>${t('Quét ổ đĩa để tìm node_modules, vendor, build... trong các dự án.')}</p><button class="btn pri" data-act="scan">${t('Quét ổ đĩa')}</button></div></div>`;
    if (!L) return html;
    const by = new Map(L.rows.map((r) => [r.id, r.size]));
    return `${html}<div class="sec"><div class="hdr"><h2>${t('Trong các dự án')} <span class="tag">${num(L.total)}, ${size(L.bytes)}</span></h2><div class="acts"><button class="btn sm" data-act="devOld">${t('Chọn dự án không sửa trong {n} tháng', { n: S.settings.OldMonths })}</button><button class="btn sm" data-act="none">${t('Bỏ chọn')}</button></div></div>
      ${stale()}<div class="note">${icon('warn')}<span>${t('Đưa vào Thùng rác. Muốn chạy lại dự án thì phải cài hoặc build lại, cần mạng.')}</span></div>
      <div class="card">${L.rows.slice(0, S.shown).map((r) => row(r, r.size, S.sel.has(r.id), r.measured ? '' : t('Chưa đo'), `${t('Dự án sửa lần cuối')} ${date(r.time)}, ${t('khôi phục bằng')} ${esc(r.restore)}${r.shared ? `. ${t('Dùng chung kho pnpm nên thực tế giải phóng ít hơn')}` : ''}`)).join('') || `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div></div>${more(L.rows.length)}${foot('dev', by)}`;
  },

  apps() {
    const L = S.lists.apps, title = t('Gỡ cài đặt ứng dụng'), lead = t('Mở trình gỡ cài đặt chính thức của từng ứng dụng. Dung lượng do ứng dụng tự khai báo.');
    if (!L) return head('n-apps', title, lead);
    const q = S.q.toLowerCase(), l = sortApps(L.filter((a) => `${a.name} ${a.publisher}`.toLowerCase().includes(q)), S.sort);
    const day = (a) => (a.date ? `${a.guess ? t('Cài khoảng') : t('Cài ngày')} ${a.date.slice(6)}/${a.date.slice(4, 6)}/${a.date.slice(0, 4)}` : '');
    const opts = [['size', t('Dung lượng lớn nhất')], ['sizeAsc', t('Dung lượng nhỏ nhất')], ['new', t('Mới cài nhất')], ['old', t('Cài lâu nhất')], ['name', t('Tên A đến Z')], ['nameDesc', t('Tên Z đến A')], ['publisher', t('Nhà phát hành')]];
    return head('n-apps', title, lead, `<input type="search" id="q" placeholder="${t('Tìm ứng dụng')}" value="${esc(S.q)}"><select id="sort" aria-label="${t('Sắp xếp')}">${opts.map(([v, n]) => `<option value="${v}" ${S.sort === v ? 'selected' : ''}>${n}</option>`).join('')}</select><button class="btn" data-act="reload">${t('Tải lại')}</button>`) +
      `<p class="lead" style="margin-bottom:12px">${t('{n} ứng dụng, {s}', { n: num(l.length), s: size(l.reduce((x, a) => x + a.size, 0)) })}</p>
      <div class="card">${l.map((a) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto auto"><div class="p"><b>${esc(a.name)}</b><small>${esc([a.publisher, a.version, day(a)].filter(Boolean).join(' · '))}</small></div><span class="sz">${a.size ? size(a.size) : `<small>${t('Không rõ')}</small>`}</span><button class="btn sm" data-uninstall="${a.id}">${t('Gỡ cài đặt')}</button></div>`).join('') || `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div>`;
  },

  startup() {
    const L = S.lists.startup, title = t('Quản lý khởi động'), lead = t('Tắt bớt để máy khởi động nhanh hơn. Chỉ tắt chứ không xóa, bật lại lúc nào cũng được.');
    if (!L) return head('startup', title, lead);
    return head('startup', title, lead, `<button class="btn" data-tool="taskmgr">${t('Mở Task Manager')}</button>`) +
      `<div class="card">${L.map((s) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto"><div class="p"><b>${esc(s.name)}</b>${s.admin ? `<span class="tag w">${t('Cần quyền quản trị')}</span>` : ''}<small class="p" title="${esc(s.command)}">${esc(s.command)}</small></div><button class="sw ${s.on ? 'on' : ''}" role="switch" aria-checked="${s.on}" aria-label="${esc(s.name)}" data-startup="${esc(s.id)}" ${s.admin ? 'disabled' : ''}></button></div>`).join('') || `<div class="empty"><p>${t('Không có chương trình nào')}</p></div>`}</div>`;
  },

  history() {
    const L = S.lists.history || [], K = { junk: t('Dọn dẹp rác'), large: t('Tệp dung lượng lớn'), old: t('Tệp lâu không dùng'), dup: t('Tệp trùng lặp'), dev: t('Dọn dẹp cho lập trình'), empty: t('Thư mục rỗng') };
    return head('history', t('Lịch sử dọn dẹp'), t('Chỉ lưu trên máy này.'), `<button class="btn" data-tool="bin">${t('Mở Thùng rác')}</button>${L.length ? `<button class="btn" data-act="historyClear">${t('Xóa lịch sử')}</button>` : ''}`) +
      (L.length ? `<div class="card">${L.map((h) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto"><div><b>${K[h.kind] || esc(h.kind)}</b><small>${stamp(h.time)}, ${num(h.files)} ${t('mục')}${h.skipped ? `, ${t('bỏ qua {n}', { n: num(h.skipped) })}` : ''}</small></div><span class="sz">${size(h.bytes)}</span></div>`).join('')}</div>` : blank('history', t('Chưa dọn lần nào'), ''));
  },

  tools: () => head('tools', t('Công cụ Windows'), t('Những phần cần quyền quản trị thì nên để công cụ chính thức của Windows làm.')) +
    `<div class="card">${[['cleanmgr', t('Dọn đĩa (Disk Cleanup)'), t('Dọn file cập nhật Windows, bản Windows cũ.')], ['storage', t('Bộ nhớ (Storage Sense)'), t('Tự động dọn file tạm và Thùng rác theo lịch.')], ['apps', t('Ứng dụng và tính năng'), t('Gỡ cả ứng dụng cài từ Microsoft Store.')], ['bin', t('Mở Thùng rác'), t('Xem lại, khôi phục hoặc xóa hẳn.')]]
      .map(([id, n, d]) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto"><div><b>${n}</b><small>${d}</small></div><button class="btn sm" data-tool="${id}">${t('Mở')}</button></div>`).join('')}</div>`,

  settings() {
    const s = S.settings, sel = (k, o) => `<select data-set="${k}">${o.map(([v, n]) => `<option value="${v}" ${s[k] === v ? 'selected' : ''}>${n}</option>`).join('')}</select>`;
    const f = (n, d, c) => `<div class="field"><div><b>${n}</b>${d ? `<small>${d}</small>` : ''}</div>${c}</div>`;
    const sw = (kind, v, on, label) => `<button class="sw ${on ? 'on' : ''}" role="switch" aria-checked="${!!on}" aria-label="${esc(label)}" data-${kind}="${esc(v)}"></button>`;
    const n = (k, min, max) => `<input type="number" data-set="${k}" min="${min}" max="${max}" value="${s[k]}">`;
    return head('n-settings', t('Cài đặt'), `HOLO Clean ${esc(S.version)}`) +
      `<div class="sec"><h2>${t('Giao diện')}</h2><div class="card">${f(t('Tên gọi'), t('Hiện ở lời chào trang chủ'), `<input type="text" data-set="Name" maxlength="40" value="${esc(s.Name)}" placeholder="${esc(S.user)}">`)}
      ${f(t('Ngôn ngữ'), '', sel('Lang', [['vi', 'Tiếng Việt'], ['en', 'English']]))}${f(t('Chế độ màu'), '', sel('Mode', [['system', t('Theo Windows')], ['light', t('Sáng')], ['dark', t('Tối')]]))}
      ${f(t('Màu chủ đạo'), '', `<div class="sws">${[['blue', '#1463f3'], ['green', '#0c8a4a'], ['violet', '#6d3fe0'], ['orange', '#c2500a'], ['pink', '#c42472']].map(([k, c]) => `<button data-accent="${k}" class="${s.Accent === k ? 'on' : ''}" style="background-color:${c}" aria-label="${k}"></button>`).join('')}</div>`)}</div></div>
      <div class="sec"><h2>${t('Quét và dọn')}</h2><div class="card">${f(t('Tệp lớn từ (MB)'), '', n('LargeMb', 10, 100000))}${f(t('Tệp cũ hơn (tháng)'), '', n('OldMonths', 1, 120))}${f(t('Tìm trùng từ (MB)'), t('Nhỏ hơn thì tìm kỹ hơn nhưng lâu hơn'), n('DupMb', 1, 10000))}${f(t('Giữ file tạm trong (giờ)'), t('Tối thiểu 24 giờ, để không xóa nhầm file đang dùng'), n('TempHours', 24, 8760))}</div></div>
      <div class="sec"><h2>${t('Ổ đĩa cần quét')}</h2><div class="card">${S.drives.map((x) => f(`${t('Ổ')} ${esc(x.name.slice(0, 2))}${x.label ? ` (${esc(x.label)})` : ''}`, '', sw('drive', x.name, !s.SkipDrives.includes(x.name), x.name))).join('')}</div></div>
      <div class="sec"><h2>${t('Kết quả quét')}</h2><div class="card">${f(t('Lưu kết quả quét'), t('Mở lại là thấy ngay. Tệp lưu trên máy này có tên thư mục và tên các tệp lớn. Tắt đi là xóa luôn.'), sw('flag', 'KeepScan', s.KeepScan, t('Lưu kết quả quét')))}${f(t('Tự quét lại khi mở'), t('Chạy nền sau khi hiện kết quả lần trước'), sw('flag', 'AutoScan', s.AutoScan, t('Tự quét lại khi mở')))}${f(t('Xóa kết quả đã lưu'), t('Gồm danh sách thư mục, tệp và mã so sánh tệp trùng'), `<button class="btn sm" data-act="forget">${t('Xóa')}</button>`)}</div></div>
      <div class="sec"><div class="hdr"><h2>${t('Thư mục loại trừ')}</h2><button class="btn sm" data-act="exclude">${t('Thêm thư mục')}</button></div><div class="card">${s.Excluded.map((x) => `<div class="field"><span>${esc(x)}</span><button class="btn sm" data-unexclude="${esc(x)}">${t('Bỏ')}</button></div>`).join('') || `<div class="field"><small>${t('Không bao giờ xóa gì trong các thư mục này. Chưa có thư mục nào.')}</small></div>`}</div></div>
      <div class="sec"><h2>${t('Cập nhật')}</h2><div class="card">${f(t('Phiên bản {v}', { v: esc(S.version) }), S.up?.newer ? t('Có phiên bản mới {v}.', { v: esc(S.up.latest) }) : '', `<button class="btn sm" data-act="checkUpdate">${t('Kiểm tra bản mới')}</button>`)}${f(t('Tự kiểm tra bản mới'), t('Mỗi ngày một lần khi mở ứng dụng, hỏi trang phát hành trên GitHub. Không gửi tên tệp hay kết quả quét.'), sw('flag', 'UpdateCheck', s.UpdateCheck, t('Tự kiểm tra bản mới')))}</div></div>
      <div class="sec"><h2>${t('Giới thiệu và điều khoản')}</h2><div class="card">${f(t('Phần mềm tự do, giấy phép GPL-3.0'), t('Cung cấp nguyên trạng, không bảo hành. Tác giả không chịu trách nhiệm với bản do người khác sửa hoặc đóng gói lại.'), `<button class="btn sm" data-act="terms">${t('Xem điều khoản')}</button>`)}${f(t('Dữ liệu của HOLO Clean'), t('Cài đặt, lịch sử và kết quả quét nằm trên máy này, không gửi đi đâu.'), `<button class="btn sm" data-tool="data">${t('Mở')}</button>`)}</div></div>`;
  },
};
// Ứng dụng thiếu số liệu (dung lượng, ngày, nhà phát hành) luôn nằm cuối, dù xếp chiều nào
function sortApps(list, how) {
  const name = (a, b) => a.name.localeCompare(b.name, 'vi', { sensitivity: 'base', numeric: true });
  const by = (key, dir) => (a, b) => (!a[key] - !b[key]) || (a[key] < b[key] ? -dir : a[key] > b[key] ? dir : 0) || name(a, b);
  const how2 = { size: by('size', -1), sizeAsc: by('size', 1), new: by('date', -1), old: by('date', 1), name, nameDesc: (a, b) => name(b, a),
    publisher: (a, b) => (!a.publisher - !b.publisher) || a.publisher.localeCompare(b.publisher, 'vi', { sensitivity: 'base' }) || name(a, b) };
  return [...list].sort(how2[how] || how2.size);
}
const LOCK = () => ({ system: t('Windows hoặc chương trình'), app: t('Ứng dụng quản lý'), data: t('Dữ liệu quan trọng'), excluded: t('Đã loại trừ') });
const openBtn = (p) => `<button class="exp" data-open="${esc(p)}" title="${t('Mở trong Explorer')}" aria-label="${t('Mở trong Explorer')}">${icon('open')}</button>`;
function row(f, sz, on, lock, sub) {
  const i = f.path.lastIndexOf('\\');
  return `<div class="row ${lock ? 'off' : ''}"><input type="checkbox" data-id="${esc(f.id)}" ${on ? 'checked' : ''} ${lock || S.summary?.stale ? 'disabled' : ''} aria-label="${esc(f.path)}"><div class="p" title="${esc(f.path)}"><b>${esc(f.path.slice(i + 1))}</b>${lock ? `<span class="tag w">${icon('lock')}${lock}</span>` : ''}${f.project ? `<span class="tag">${t('Trong dự án')}</span>` : ''}${f.linked ? `<span class="tag w" title="${t('File này còn tên khác trên ổ đĩa. Xóa một tên không giải phóng dung lượng.')}">${t('Có tên khác')}</span>` : ''}<small class="p">${esc(f.path.slice(0, i))}</small>${sub ? `<small>${sub}</small>` : f.time ? `<small>${date(f.time)}</small>` : ''}</div><span class="sz">${sz ? size(sz) : ''}</span>${openBtn(f.path)}</div>`;
}
const more = (n) => (n > S.shown ? `<p style="text-align:center;margin:14px"><button class="btn" data-act="showMore">${t('Hiện thêm')}</button></p>` : '');
function foot(kind, by) {
  if (S.summary?.stale) return '';
  let b = 0; S.sel.forEach((id) => { b += by.get(id) || 0; });
  return `<div class="foot"><span>${S.sel.size ? t('Đã chọn {n} mục, {s}', { n: num(S.sel.size), s: size(b) }) : t('Chưa chọn mục nào')}</span><button class="btn danger" data-trash="${kind}" data-bytes="${b}" ${S.sel.size ? '' : 'disabled'}>${kind === 'empty' ? t('Xóa thư mục rỗng') : t('Đưa vào Thùng rác')}</button></div>`;
}
function filePage(kind, title, lead, timeLabel) {
  const ic = kind;
  if (!S.summary?.live) return needScan(ic, title, lead);
  const L = S.lists[kind]; if (!L) return head(ic, title, lead);
  if (!L.rows.length) return head(ic, title, lead, scanBtn()) + stale() + blank('check', t('Không tìm thấy'), '');
  const by = new Map(L.rows.map((r) => [r.id, r.size]));
  return head(ic, title, lead, `${kind === 'empty' ? `<button class="btn" data-act="all">${t('Chọn tất cả')}</button>` : ''}<button class="btn" data-act="none">${t('Bỏ chọn')}</button>${scanBtn()}`) + stale() +
    `<p class="lead" style="margin-bottom:12px">${num(L.total)} ${t('mục')}${L.bytes ? `, ${size(L.bytes)}` : ''}</p>
    <div class="card">${L.rows.slice(0, S.shown).map((r) => row(r, r.size, S.sel.has(r.id), r.locked ? LOCK()[r.locked] : '', r.time ? `${timeLabel} ${date(r.time)}` : '')).join('')}</div>${more(L.rows.length)}${foot(kind, by)}`;
}
function junkPage(groups, ic, title, lead) {
  const G = { system: t('Hệ thống'), browser: t('Trình duyệt'), dev: t('Cache công cụ'), ai: t('Model đã tải') };
  const again = `<button class="btn" data-act="junkScan">${t('Tính lại')}</button>`;
  if (!S.junk) return head(ic, title, lead) + blank(ic, t('Đang tính...'), '');
  const l = S.junk.filter((c) => groups.includes(c.group)), pick = l.filter((c) => S.junkSel.has(c.id) && !c.busy);
  if (!l.length) return head(ic, title, lead, again) + blank('check', t('Không có gì để dọn'), '');
  return head(ic, title, lead, `${again}<button class="btn pri" data-act="junkClean" data-ids="${pick.map((c) => c.id).join(',')}" ${pick.length ? '' : 'disabled'}>${t('Dọn dẹp')} ${pick.length ? `(${size(pick.reduce((a, c) => a + c.size, 0))})` : ''}</button>`) +
    groups.map((g) => { const x = l.filter((c) => c.group === g); return x.length ? `<div class="sec"><h2>${g === 'browser' ? icon('browser') : ''}${G[g]}</h2><div class="card">${x.map((c) => `<label class="row ${c.busy ? 'off' : ''}"><input type="checkbox" data-junk="${c.id}" ${S.junkSel.has(c.id) && !c.busy ? 'checked' : ''} ${c.busy ? 'disabled' : ''}><div><b>${esc(t(c.name))}</b>${c.busy ? `<span class="tag w">${t('Hãy đóng {n} trước', { n: esc(c.busy) })}</span>` : ''}<small>${esc(t(c.note))} ${num(c.files)} ${t('tệp')}.</small></div><span class="sz">${size(c.size)}</span>${c.path ? openBtn(c.path) : '<span></span>'}</label>`).join('')}</div></div>` : ''; }).join('');
}

/* ---------- hộp thoại ---------- */
function ask(title, body, yes, danger) {
  return new Promise((ok) => {
    const back = document.activeElement;
    $('#modal').innerHTML = `<div class="dlg" role="dialog" aria-modal="true"><h2>${title}</h2>${body}<div class="acts"><button class="btn" data-x>${t('Hủy')}</button><button class="btn ${danger ? 'danger' : 'pri'}" data-y>${yes}</button></div></div>`;
    const end = (v) => { $('#modal').innerHTML = ''; document.removeEventListener('keydown', key); back?.focus?.(); ok(v); };
    const key = (e) => { if (e.key === 'Escape') end(false); };
    document.addEventListener('keydown', key);
    $('#modal [data-x]').onclick = () => end(false); $('#modal [data-y]').onclick = () => end(true); $('#modal [data-x]').focus();
  });
}
const TERMS = () => `<ul><li>${t('Phần mềm được cung cấp nguyên trạng, không bảo hành. Bạn tự chịu trách nhiệm khi xóa file.')}</li><li>${t('Hãy sao lưu dữ liệu quan trọng và xem kỹ danh sách trước khi dọn.')}</li><li>${t('File rác và cache bị xóa thẳng. File bạn tự chọn được đưa vào Thùng rác.')}</li><li>${t('Tác giả chỉ chịu trách nhiệm với bản phát hành chính thức, không chịu trách nhiệm với bản do người khác sửa hoặc đóng gói lại.')}</li><li>${t('Toàn văn nằm trong file MIEN-TRU-TRACH-NHIEM.md và LICENSE cạnh chương trình.')}</li></ul>`;
function welcome() {
  $('#modal').innerHTML = `<div class="dlg" role="dialog" aria-modal="true"><h2>${t('Chào mừng đến với HOLO Clean')}</h2><p>${t('Trước khi bắt đầu, hãy đọc và đồng ý các điều sau.')}</p>${TERMS()}<label class="ck"><input type="checkbox" id="agree">${t('Tôi đã đọc và đồng ý')}</label><div class="acts"><button class="btn" data-lang>${S.settings.Lang === 'en' ? 'Tiếng Việt' : 'English'}</button><button class="btn pri" id="start" disabled>${t('Bắt đầu')}</button></div></div>`;
  $('#agree').onchange = (e) => { $('#start').disabled = !e.target.checked; };
  $('#modal [data-lang]').onclick = async () => { await save({ Lang: S.settings.Lang === 'en' ? 'vi' : 'en' }); welcome(); };
  $('#start').onclick = async () => { await call('accept'); S.settings.Accepted = S.terms; $('#modal').innerHTML = ''; checkUpdate(); };
}
async function report(r, toBin) {
  if (!r) return;
  S.drives = await call('drives');
  if (!r.skipped && !r.notes.length) { toast(r.bytes ? (toBin ? t('Đã đưa {n} mục ({s}) vào Thùng rác. Đổ Thùng rác để lấy lại dung lượng.', { n: num(r.files), s: size(r.bytes) }) : t('Đã giải phóng {s}', { s: size(r.bytes) })) : t('Đã xong, {n} mục', { n: num(r.files) })); return; }
  await ask(toBin ? t('Đã đưa {n} mục ({s}) vào Thùng rác', { n: num(r.files), s: size(r.bytes) }) : t('Đã giải phóng {s}', { s: size(r.bytes) }),
    `<p>${t('Bỏ qua {n} mục đang được dùng hoặc không đủ điều kiện xóa.', { n: num(r.skipped) })}</p>${r.notes.length ? `<ul>${r.notes.map((x) => `<li>${esc(reason(x))}</li>`).join('')}</ul>` : ''}`, t('Đã hiểu'));
}

/* ---------- hành động ---------- */
async function junkScan() {
  const r = await guard(() => call('junkScan')); if (!r) return;
  S.junk = r; S.junkSel = new Set(r.filter((c) => c.on).map((c) => c.id)); draw();
}
async function junkClean(ids) {
  const l = S.junk.filter((c) => ids.includes(c.id)); if (!l.length) return;
  const ok = await ask(t('Dọn {s}?', { s: size(l.reduce((a, c) => a + c.size, 0)) }), `<p>${t('Các mục sau sẽ bị xóa hẳn, không vào Thùng rác:')}</p><ul>${l.map((c) => `<li>${esc(t(c.name))}: ${size(c.size)}</li>`).join('')}</ul>`, t('Dọn dẹp'), l.some((c) => !c.on));
  if (!ok) return;
  const r = await job(t('Đang dọn dẹp...'), 'junk', () => call('junkClean', { ids }));
  await junkScan(); await report(r); draw();
}
async function load(page, keep) {
  if (!keep) { S.sel = new Set(); S.shown = 200; }
  if (page === 'analyze' && S.summary?.live) { try { S.folder = await call('folder', { path: S.path }); } catch { S.path = ''; S.folder = await guard(() => call('folder', { path: '' })); } }
  if (['large', 'old', 'dup', 'dev', 'empty'].includes(page) && S.summary?.live && !S.busy) S.lists[page] = await guard(() => call('list', { kind: page }));
  if (['apps', 'startup', 'history'].includes(page)) S.lists[page] = await guard(() => call(page));
  if (S.page === page) draw();
}
async function go(page) { S.page = page; S.menu = false; if (MORE().some(([id]) => id === page)) S.more = true; draw(); await load(page); }
async function scan() {
  S.menu = false;
  if (S.bg?.kind === 'measure') { S.bg.quiet = true; post('cancel', { slot: 'index' }); await S.bg.done; }
  if (!await background('scan', 'scan')) return;
  S.lists = { apps: S.lists.apps, startup: S.lists.startup, history: S.lists.history }; S.folder = null;
  await load(S.page);
  if (S.summary.devPending) await measure();
}
// Rất nhiều file nhỏ nên đo sau khi đã có kết quả chính
async function measure() {
  if (S.bg || S.busy?.slot === 'index' || !S.summary?.devPending || S.summary.stale) return;
  const r = await background('measure', 'devMeasure');
  if (r && ['analyze', 'dev'].includes(S.page)) await load(S.page, true);
}
async function folder(p) {
  S.path = p; S.page = 'analyze';
  if (!S.summary?.live) { draw(); return; }
  const f = await guard(() => call('folder', { path: p })); if (f) S.folder = f;
  draw(); $('.page').scrollTop = 0;
}
async function save(patch) { const s = await guard(() => call('save', { settings: { ...S.settings, ...patch } })); if (s) S.settings = s; theme(); draw(); }
const dark = matchMedia('(prefers-color-scheme: dark)');
function theme() {
  const s = S.settings, e = document.documentElement;
  e.dataset.theme = s.Mode === 'dark' || (s.Mode === 'system' && dark.matches) ? 'dark' : 'light'; e.dataset.accent = s.Accent; e.lang = s.Lang;
}
dark.addEventListener('change', theme);

async function checkUpdate(force) {
  const u = await (force ? guard(() => call('updateCheck', { force: true })) : call('updateCheck').catch(() => null));
  if (!u) return;
  S.up = u;
  if (force) { localStorage.removeItem('cl.hideup'); if (!u.newer) toast(t('Bạn đang dùng bản mới nhất.')); }
  draw();
}
async function update() {
  if (!await ask(t('Cập nhật lên bản {v}?', { v: esc(S.up.latest) }), `<p>${t('HOLO Clean tải bộ cài từ trang phát hành trên GitHub, kiểm tra mã SHA-256, tự đóng rồi mở bộ cài. Cài đặt và lịch sử được giữ nguyên.')}</p>`, t('Cập nhật ngay'))) return;
  S.upBusy = true; draw();
  const ok = await guard(() => call('updateStart'));
  S.upBusy = false; draw();
  if (ok) await guard(() => call('updateInstall'));
}
const ACT = {
  checkUpdate: () => checkUpdate(true), update, upCancel: () => post('cancel', { slot: 'update' }), upHide: () => { localStorage.setItem('cl.hideup', S.up.latest); draw(); },
  devMeasure: measure, bgCancel: () => post('cancel', { slot: 'index' }),
  forget: async () => { if (await guard(() => call('forget'))) toast(t('Đã xóa kết quả quét đã lưu.')); },
  more: () => { S.more = !S.more; draw(); }, menu: () => { S.menu = !S.menu; draw(); }, cancel: () => post('cancel', { slot: S.busy?.slot || '' }), scan,
  junkScan: () => { S.menu = false; S.junk = null; draw(); junkScan(); },
  cleanNow: () => junkClean(S.junk.filter((c) => c.on && !c.busy && (c.group === 'system' || c.group === 'browser')).map((c) => c.id)),
  junkClean: (el) => junkClean(el.dataset.ids.split(',')),
  dupScan: async () => { const r = await job(t('Đang so sánh nội dung...'), 'index', () => call('dupScan')); if (r) { S.lists.dup = await call('list', { kind: 'dup' }); S.summary.dup = S.lists.dup.bytes; S.sel = new Set(); draw(); } },
  dupKeepNew: () => { S.sel = new Set(S.lists.dup.rows.flatMap((g) => g.files.slice(0, -1).map((f) => f.id))); draw(); }, // lõi đã xếp cũ trước, mới sau
  devOld: () => { const d = new Date(); d.setMonth(d.getMonth() - S.settings.OldMonths); S.sel = new Set(S.lists.dev.rows.filter((r) => r.measured && r.time && r.time < d).map((r) => r.id)); draw(); if (!S.sel.size) toast(t('Không tìm thấy')); },
  none: () => { S.sel = new Set(); draw(); }, all: () => { S.sel = new Set(S.lists[S.page].rows.map((r) => r.id)); draw(); },
  showMore: () => { S.shown += 300; draw(); }, reload: () => load(S.page),
  exclude: async () => { const s = await guard(() => call('pickFolder')); if (s) { S.settings = s; draw(); } },
  historyClear: async () => { if (await ask(t('Xóa lịch sử?'), '', t('Xóa lịch sử'), true)) { await call('historyClear'); load('history'); } },
  terms: () => ask(t('Điều khoản sử dụng'), TERMS(), t('Đã hiểu')),
};
document.addEventListener('mousedown', (e) => {
  const w = e.target.closest('[data-win]'); if (!w || e.button || e.target.closest('button')) return;
  if (w.dataset.win === 'drag' && e.detail === 2) post('window', { cmd: 'max' }); else post('window', { cmd: w.dataset.win });
});
document.addEventListener('click', async (e) => {
  const b = e.target.closest('button');
  if (S.menu && !e.target.closest('.split')) { S.menu = false; draw(); }
  if (!b || b.disabled) return;
  const d = b.dataset;
  if (b.closest('label')) e.preventDefault();
  if (d.win) post('window', { cmd: d.win });
  else if (d.go) go(d.go);
  else if (d.act) ACT[d.act](b);
  else if ('folder' in d) folder(d.folder);
  else if (d.open) guard(() => call('open', { path: d.open }));
  else if (d.tool) guard(() => call('tool', { name: d.tool }));
  else if (d.flag) save({ [d.flag]: S.settings[d.flag] ? 0 : 1 });
  else if (d.drive) save({ SkipDrives: S.settings.SkipDrives.includes(d.drive) ? S.settings.SkipDrives.filter((x) => x !== d.drive) : [...S.settings.SkipDrives, d.drive] });
  else if (d.accent) save({ Accent: d.accent });
  else if (d.unexclude) save({ Excluded: S.settings.Excluded.filter((x) => x !== d.unexclude) });
  else if (d.startup) { const it = S.lists.startup.find((x) => x.id === d.startup); if ((await guard(() => call('startupSet', { id: it.id, on: !it.on }))) !== undefined) load('startup'); }
  else if (d.uninstall) { const a = S.lists.apps.find((x) => x.id === Number(d.uninstall)); if (await ask(t('Gỡ {n}?', { n: esc(a.name) }), `<p>${t('Trình gỡ cài đặt của ứng dụng sẽ mở ra. Làm theo hướng dẫn trong đó.')}</p>`, t('Gỡ cài đặt'), true)) guard(() => call('uninstall', { id: a.id, name: a.name })); }
  else if (d.trash) {
    const kind = d.trash, ids = [...S.sel], bin = kind !== 'empty';
    const ok = await ask(bin ? t('Đưa {n} mục vào Thùng rác?', { n: num(ids.length) }) : t('Xóa {n} thư mục rỗng?', { n: num(ids.length) }), bin ? `<p>${t('Tổng {s}. Bạn có thể khôi phục từ Thùng rác, dung lượng chỉ thật sự trống sau khi đổ Thùng rác. File trong OneDrive cũng sẽ mất trên các máy khác.', { s: size(Number(d.bytes)) })}</p>` : '', bin ? t('Đưa vào Thùng rác') : t('Xóa thư mục rỗng'), true);
    if (!ok) return;
    const r = await job(t('Đang đưa vào Thùng rác...'), 'index', () => call('trash', { kind, ids }));
    const init = await call('init'); if (init.summary) S.summary = init.summary;
    await load(kind); await report(r, bin); junkScan();
  }
});
document.addEventListener('change', (e) => {
  const d = e.target.dataset, c = e.target.checked;
  if (d.junk) { if (c) S.junkSel.add(d.junk); else S.junkSel.delete(d.junk); draw(); }
  else if (d.id) { const id = S.page === 'empty' ? d.id : Number(d.id); if (c) S.sel.add(id); else S.sel.delete(id); draw(); }
  else if (e.target.id === 'sort') { S.sort = e.target.value; localStorage.setItem('cl.sort', S.sort); draw(); $('.page').scrollTop = 0; }
  else if (d.set) save({ [d.set]: e.target.type === 'number' ? Number(e.target.value) || 0 : e.target.value });
});
document.addEventListener('input', (e) => { if (e.target.id === 'q') { S.q = e.target.value; draw(); } });
document.addEventListener('keydown', (e) => { if ((e.ctrlKey && 'rpfRPF+-='.includes(e.key)) || e.key === 'F5' || e.key === 'F3') e.preventDefault(); });
document.addEventListener('dragover', (e) => e.preventDefault()); document.addEventListener('drop', (e) => e.preventDefault());

(async () => {
  const i = await call('init');
  Object.assign(S, { version: i.version, user: i.user, settings: i.settings, drives: i.drives, summary: i.summary, terms: i.terms });
  if (S.summary) S.summary.live = false; // số liệu lần trước chỉ để xem, muốn xóa phải quét lại
  theme(); draw();
  if (S.settings.Accepted < i.terms) welcome();
  junkScan(); checkUpdate();
  const seen = !!S.summary, old = await guard(() => call('loadIndex'));
  if (old && !S.bg && !S.summary?.live) { S.summary = old; await load(S.page); }
  if (seen && S.settings.AutoScan && !S.bg) scan(); // chỉ tự quét nếu người dùng đã từng quét
})();
