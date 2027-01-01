"use strict";

const $ = selector => document.querySelector(selector);
const $$ = selector => Array.from(document.querySelectorAll(selector));
const videos = {
  cup: {name: "こぼさない一歩", chapters: [[0,"振動の強さ"],[24,"持ち方の調整"],[31,"水を運ぶ"],[80,"水の補給"],[91,"リザルト"]]},
  sushi: {name: "VR寿司弾丸", chapters: [[0,"遊び方"],[15,"注文の表示"],[21,"寿司を届ける"],[27,"クレーマー対応"],[43,"リザルト"]]}
};

// 同じURLを開き直したときにも、該当する作品とコード一覧を表示する。
const tabLinks = $$("[data-tab]");
function selectWork(key) {
  tabLinks.forEach(link => {
    const chosen = link.dataset.tab === key;
    link.classList.toggle("active", chosen);
    if (chosen) link.setAttribute("aria-current", "true");
    else link.removeAttribute("aria-current");
    $(link.hash).hidden = !chosen;
  });
}
function followLocation(scroll) {
  const target = document.getElementById(location.hash.slice(1));
  const panel = target?.closest(".case");
  if (panel) selectWork(panel.id.split("-")[0]);
  if (target && scroll) target.scrollIntoView({block:"start"});
}
selectWork("cup");
followLocation(true);
window.addEventListener("hashchange", () => followLocation(true));
$$('a[href^="#"]').forEach(link => link.addEventListener("click", e => {
  if(e.ctrlKey || e.shiftKey || e.metaKey || e.altKey) return;
  const panel = $(link.hash)?.closest(".case");
  if (!panel) return;
  e.preventDefault();
  if(location.hash!==link.hash) history.pushState(null, "", link.hash);
  followLocation(true);
  const dest = $(link.hash);
  dest.setAttribute("tabindex", "-1");
  dest.focus({preventScroll:true});
}));
const mainLinks = $$("nav a");
function markSection() {
  const offset = $("header").offsetHeight+86;
  const last = window.innerHeight+window.scrollY >= document.documentElement.scrollHeight-4;
  const current = last ? mainLinks[2] : mainLinks.filter(a => $(a.hash).getBoundingClientRect().top < offset).pop();
  mainLinks.forEach(a => a.classList.toggle("current",a===current));
}
window.addEventListener("scroll",markSection,{passive:true});
window.addEventListener("resize",markSection);
markSection();

const viewer = $("#viewer");
const video = $("video");
const sourceArea = $("pre");
let currentRequest;
function openViewer(kind,title) {
  $("#view-title").textContent = title;
  $("#video-content").hidden = kind !== "video";
  $("#code-content").hidden = kind !== "code";
  viewer.showModal();
  viewer.scrollTop = 0;
}
function seek(seconds) {
  video.currentTime = seconds;
  video.play().catch(() => { /* ブラウザで自動再生が制限された場合は標準コントロールを使用 */ });
}
$$("[data-video]").forEach(link => link.addEventListener("click", e => {
  if (e.ctrlKey || e.shiftKey || e.metaKey || e.altKey || !viewer.showModal) return;
  e.preventDefault();
  const key = link.dataset.video;
  const info = videos[key];
  openViewer("video", info.name + "　プレイ動画");
  const chapters = $("#chapters");
  chapters.replaceChildren();
  info.chapters.forEach(([sec, label])=>{
    const button = document.createElement("button");
    const stamp = document.createElement("time");
    stamp.textContent = Math.floor(sec / 60) + ":" + String(sec % 60).padStart(2, "0");
    button.append(stamp,label);
    button.addEventListener("click",()=>seek(sec));
    chapters.append(button);
  });
  video.poster = $("#" + key + "-video img").src;
  video.src = link.href.split("#")[0];
  seek(Number(link.dataset.start || 0));
}));

// 公開したファイルを直接読み込み、説明に対応する行まで移動する。
const repo = "https://github.com/jy-1105/game-portfolio/blob/main/";
const codeCache = new Map();
$$("[data-line]").forEach(async link => {
  const url = link.getAttribute("href");
  const isCup = url.startsWith("source/cup/");
  const sourceUrl = url + (isCup ? "?v=927c0e1c" : "?v=5570cce0");
  const line = Number(link.dataset.line);
  const reference = repo + url + "#L" + line;
  link.href = reference;
  link.target = "_blank";
  link.rel = "noopener";
  link.addEventListener("click", async e => {
    if (e.ctrlKey || e.shiftKey || e.metaKey || e.altKey || !viewer.showModal) return;
    e.preventDefault();
    const name = url.split("/").pop();
    const description = $$('.source-list a').find(a => a.href === reference)?.querySelector("span");
    $("#code-blurb").textContent = link.dataset.blurb || description?.textContent || "コードの該当行を表示しています。";
    $("#raw").href = sourceUrl;
    $("#github-line").href = reference;
    sourceArea.textContent = "読み込み中…";
    openViewer("code",name);
    const request = new AbortController();
    currentRequest = request;
    try {
      let source = codeCache.get(url) || window.fileSources?.[url];
      if (!source) {
        const response = await fetch(sourceUrl,{signal:request.signal});
        if(!response.ok) throw new Error("HTTP " + response.status);
        source = await response.text();
        codeCache.set(url,source);
      }
      if (request.signal.aborted) return;
      const rows = source.split(/\r?\n/).map((text,i)=>{
        const row = document.createElement("span");
        const num = document.createElement("i");
        num.textContent = i+1;
        num.setAttribute("aria-hidden","true");
        row.append(num, text || " ");
        if(i+1===line) row.classList.add("highlight");
        if(text.trim().startsWith("//")) row.classList.add("comment");
        return row;
      });
      sourceArea.replaceChildren(...rows);
      const active = rows[line-1];
      sourceArea.scrollTop = active.offsetTop - sourceArea.offsetTop - 70;
      sourceArea.scrollLeft = 0;
    } catch (err) {
      if(!request.signal.aborted) sourceArea.textContent = "  コードを読み込めませんでした。下のリンクからGitHubでご覧ください。";
    }
  });
});
$(".close").addEventListener("click",()=>viewer.close());
viewer.addEventListener("click",e=>{
  if(e.target!==viewer) return;
  const b=viewer.getBoundingClientRect();
  if(e.clientX<b.left||e.clientX>b.right||e.clientY<b.top||e.clientY>b.bottom) viewer.close();
});
viewer.addEventListener("close",()=>{
  currentRequest?.abort();
  video.pause();
  video.removeAttribute("src");
  video.removeAttribute("poster");
  video.load();
  sourceArea.replaceChildren();
});
