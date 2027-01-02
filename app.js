
"use strict";
const {images,links,files,firmware,repo,csv}=JSON.parse(document.getElementById("archive").textContent);
const projects={
cup:{title:"こぼさない一歩",label:"卒業研究　個人制作",date:"2026年6月〜12月",cover:"cup",coverAlt:"実物のカップを傾け、病院の廊下で水を運ぶ様子",tech:"Unity / C# / Arduino",time:"1:43",size:"256",filename:"Kobosanai-Ippo.exe",env:"キーボードのみでも操作可能",
intro:"振動するカップを傾け、<span class=nowrap>水を残して</span>ゴールを目指します。",
roles:[["担当","企画・デバイス製作・ゲーム全体の実装"]],
result:'<span>BGMの事前読み込みで操作開始時の負荷を軽減</span><span>自宅ステージの最大フレーム時間 <b>92.4 → 8.2 ms</b></span>',
credits:[["担当","企画、カップ型デバイスの製作、マイコン制御、ゲーム全体の実装。室内の3Dモデルと水のシェーダーには既存素材を使用しました。"],["開発環境","Unity 2022.3.30f1（C#）、Arduino（C/C++）、ATOM Matrix、Wi-Fi・UDP通信"]],
chapters:[[0,"振動の強さ"],[24,"持ち方の調整"],[31,"水を運ぶ"],[80,"水の補給"],[91,"リザルト"]],
scenes:[
{tag:"入力補正",title:"持ち方が変わっても、<br>「前」をそろえる",pictures:["grip-1","grip-2","grip-3"],steps:["まっすぐ持つ","前に傾ける","元に戻す"],start:1,grip:true,alt:"ゲーム内の「持ち方の調整」画面",text:"持ち方による方向のずれを防ぐため、最初に画面側へ傾けた方向を「前」として記録します。",note:"内積で前傾時の加速度から鉛直成分を除き、外積で前後・左右の軸を求めます。",sample:"CupGripCalibration.cs",page:4,sec:24},
{tag:"振動制御",title:"手の震えと水の流れを<br>振動で伝える",pictures:["c-005"],alt:"振動部とセンサーを取り付けたカップ型デバイスの外観と内部",text:"手の震えは低い周波数、水がこぼれる感触は高い周波数で表現しました。二つの振動をマイコンで合成して、手元に伝えます。",note:"強さが上限を超えたときは、二つの振動の比率を保ったまま弱めます。",sample:"CupDeviceController.ino",page:5,sec:0},
{tag:"キー操作",title:"反対のキーで<br>傾く勢いを抑える",pictures:["c-006","c-007","c-008"],steps:["左キーで戻す","右キーで止める","水平に保つ"],alt:"方向キーを切り替えながらカップを支える様子",text:"キーを離してもカップは傾き続けます。水平に近づいたら反対のキーで勢いを抑え、行き過ぎないように調整します。",note:"方向キーを切り替え、水平から11°以内で操作した時間が合計0.5秒に達すると成功です。",sample:"SteerBalance.cs",line:130,page:6},
{tag:"壁際の表示",title:"壁に近づいても<br>手とカップが見える",pictures:["c-009","c-010"],steps:["修正前","修正後"],start:1,alt:"病院の壁に近づいたときの表示を比較",text:"病院の壁際では、カメラとカップの間に壁が入り込んでいました。シェーダーで手とカップの描画深度を調整し、位置や大きさを変えずに表示します。",note:"水の揺れは実際の位置から計算します。自動検証で、手・水面・カップの縁の計5点がすべて表示されることを確認しました。",page:7}
]},
sushi:{title:"VR寿司弾丸",label:"チーム制作　3名",date:"2025年12月・約1か月",cover:"sushi-throw",tech:"Unity / C# / SteamVR",time:"0:57",size:"146",filename:"New Sushi Master.exe",env:"VR機器必須",
intro:"握った寿司を投げて届ける90秒間のVRゲームです。",
roles:[["担当","注文UI・着席処理・提供判定・タイマー"],["完成後の個人改修","2026年9月〜2027年1月"]],
result:'<span>序盤も見返せるリプレイ</span><span>最後の25秒 → <b>成功場面を最大3つ自動選出</b></span>',
credits:[["制作時の担当","客の頭上に注文を表示するUIの提案・実装、着席処理、注文と寿司の照合、ゲーム全体と注文ごとのタイマー。寿司を握って投げる操作は他のメンバーが実装しました。"],["完成後の個人改修","2026年9月〜2027年1月（再検証を含む）。他のメンバーが実装した録画機能に、成功場面を選んで再生する仕組みを加えました。記録範囲と選定条件は自分で決め、実装には生成AIを活用しました。"],["開発環境","Unity 2022.3（C#）、SteamVR Plugin（OpenVR）"]],
chapters:[[0,"遊び方"],[15,"注文の表示"],[21,"寿司を届ける"],[27,"クレーマー対応"],[43,"リザルト"]],
scenes:[
{tag:"注文の表示",title:"客を見ながら<br>注文を確認できる",pictures:["sushi-throw"],alt:"客の頭上にマグロの注文と残り時間が表示されている場面",text:"誰に何を届けるかがひと目で分かるよう、客の頭上に注文の品を表示する方法を提案し、実装しました。",note:"着席すると注文が始まり、頭上のゲージが残り時間に応じて緑、黄、赤と変わります。",sample:"HeadUIFollower.cs",sec:15,page:4},
{tag:"リプレイ",timeline:true,title:"序盤の好プレイも<br>リプレイに残す",pictures:["s-012","s-013","s-014"],steps:["提供前","提供成功","提供後"],start:0,alt:"模擬入力を使って記録した成功前後の画像",text:"従来は最後の25秒だけを再生していました。投げる動作から見返せるよう、直近3秒をリングバッファに保持し、成功後の2秒を加えて最大3場面を再生します。",note:"同じ映像を繰り返さないよう、成功時刻の差が5秒未満なら優先度の高い方を、同じ優先度なら後の場面を残します。",sample:"HighlightSelector.cs",line:128,page:6},
{tag:"提供判定",title:"間違えても、<br>時間内なら届け直せる",pictures:["s-009","s-010","s-011"],steps:["卵を投げる","誤配で減点","注文を維持"],alt:"サーモンの注文に対して卵を渡したときの判定",text:"注文の制限時間は15秒。正しい寿司なら＋100点、誤配なら−10点です。誤配しても注文と期限は変わりません。",note:"同じ寿司が再び当たっても、得点が変わるのは1貫につき一度だけです。",sample:"SushiThrowable.cs",page:5,sec:21},
{tag:"得点の確定",title:"減点を先に反映し、<br>誤った記録を防ぐ",pictures:["s-005"],alt:"プレイ結果とハイスコアの表示例",text:"同じフレームで減点より先に加点すると、減点前の得点が最高記録として残ることがありました。提供時刻までに確定した減点を反映してから、正解分を加算します。",note:"得点と選んだリプレイは、PlayResultにまとめて結果画面に渡します。",sample:"ScoreManager.cs",page:3,sec:43}
]}};
const $=s=>document.querySelector(s),$$=s=>Array.from(document.querySelectorAll(s));
const ic=n=>`<svg aria-hidden="true"><use href="#${n}"/></svg>`;
const clip=t=>Math.floor(t/60)+":"+String(t%60).padStart(2,"0");
const out=(href,text,cls='')=>`<a class="tlink ${cls}" href="${href}" target="_blank" rel="noopener">${text}</a>`;
const photo=(key,alt,cls="")=>`<img class="${cls}" src="${images[key]}" alt="${alt}" draggable="false">`;
const pdf=(k,p=0)=>out(links[k].pdf+(p?'#page='+p:''),p?`説明書 ${p}ページ`:'作品説明書<span class="suffix">PDF</span>');
const launchButton=k=>!links[k].exe?"":`<button class="launch" data-win="${k}" aria-label="${projects[k].title} Windows版の起動方法とダウンロード">${ic('download')}Windows版</button>`;
const movie=(k,sec=0,title="プレイ動画")=>`<button class="mplay" data-play="${k}" data-time="${sec}">${ic("play")}${title}</button>`;
const csvLink=(key,txt)=>`<a href="${csv[key]}" download="Replay_${key}.csv" class="tlink">${txt}</a>`;
const allCode=[...files.cup,...files.sushi,firmware];
const codeFile=name=>allCode.find(f=>f.name===name);
const seeCode=(name,row,caption)=>`<button class="read" data-src="${name}" data-row="${row||codeFile(name).line}">${ic("code")}<span>${caption||name}</span></button>`;
const coverAlt=p=>p.coverAlt||p.scenes.find(scene=>scene.pictures.includes(p.cover))?.alt||p.title;
const people=k=>`<dl class="record">${projects[k].credits.map(x=>`<div><dt>${x[0]}</dt><dd>${x[1]}</dd></div>`).join('')}</dl>`;
function overview(k){
 const p=projects[k];
 return `<article class="project" aria-labelledby="${k}-title">
 <div class="still">
 <button class="poster" data-play="${k}" aria-label="${p.title}のプレイ動画 ${p.time}">${photo(p.cover,coverAlt(p),k)}<span class="duration">${ic('play')} ${p.time}</span></button>
 <div class="env"><span>${p.tech}</span><span>${p.env}</span></div>
 </div>
 <div class="summary"><div class="meta">${p.label}</div>
 <h3 id="${k}-title"><a href="#${k}">${p.title}</a></h3>
 <p>${p.intro}</p>
 <dl class="roles">${p.roles.map(([label,value])=>`<div><dt>${label}</dt><dd>${value}</dd></div>`).join("")}</dl>
 <p class="result">${p.result}</p>
 <div class="links"><a class="tlink important" href="#${k}">実装の工夫</a>${pdf(k)}<a class="tlink" href="#${k}-source">コード</a>${launchButton(k)}</div></div>
 </article>`;
}
$("#projects").innerHTML=Object.keys(projects).map(overview).join('');
function records(k){
 if(k==="cup")return `<details open class="report"><summary>BGMの事前読み込みで操作開始時の負荷を軽減</summary>
 <div class="measure"><div><p>Unity Profilerで、初回再生時のデコードがメインスレッドを占有していることを確認しました。ステージの読み込み中に、プレイ用とクリア用のBGMをバックグラウンドでデコードするように変更しました。</p><div class="line-links">${seeCode("BackgroundMusicController.cs")}${pdf(k,7)}</div></div>
 <div><table><caption>操作開始前後の最大フレーム時間</caption><thead><tr><th>ステージ</th><th>変更前</th><th>変更後</th></tr></thead><tbody><tr><td>自宅ステージ</td><td>92.4 ms</td><td>8.2 ms</td></tr><tr><td>病院ステージ</td><td>110.1 ms</td><td>9.4 ms</td></tr></tbody></table><p class="fine">Windows開発ビルド、模擬入力。操作開始の0.1秒前から0.5秒後までの最長フレームを各3回測定し、中央値を比較しました。</p></div></div></details>
 <details class="report"><summary>持ち方に合わせた入力補正（実機・模擬入力）</summary>
 <div class="measure"><div><p>実物のカップを5通りの持ち方でそれぞれ5方向に傾けました。全25通りで、画面の判定方向が実際に傾けた方向と一致しました。</p>
 <div class="line-links">${seeCode("CupGripCalibration.cs")}${pdf(k,4)}</div></div>
 <div><table><caption>模擬入力での方向判定</caption><thead><tr><th>判定方法</th><th>入力方向</th><th>判定結果</th></tr></thead><tbody><tr><td>固定軸</td><td>前</td><td>左</td></tr><tr><td>持ち方に合わせて補正</td><td>前</td><td>前</td></tr></tbody></table><p class="fine">表は模擬入力の一例です。カップを水平に90°回し、画面側に20°傾けた場合を想定しました。実機では方向のみを確認しました。</p></div></div></details>`;
 return `<details open class="report"><summary>録画処理の改善とハイライトの検証</summary>
 <div class="measure"><div><p>録画のたびに画像をGPUからCPUへ読み戻す処理をやめ、GPU上で縮小した画像の保存領域を再利用しました。</p>
 <p class="fine">非VR環境で0.5秒ごとに記録し、変更前後とも90秒ずつ3回測定しました（2026年12月30日）。</p></div>
 <div><table><caption>旧版の録画処理（ハイライト導入前）</caption><thead><tr><th>項目</th><th>変更前</th><th>変更後</th></tr></thead><tbody><tr><td>1枚の記録</td><td>6.15 ms</td><td>0.04 ms</td></tr><tr><td>保存画像50枚</td><td>791.0 MB</td><td>24.7 MB</td></tr></tbody></table><p class="fine">保存解像度は1920×1080から480×270に変更。時間はメインスレッドでの呼び出し時間、メモリは保存画像のみの値です。</p></div></div>
 <div class="measure"><div><p>現行版では成功前後を0.2秒間隔で記録します。選ばれた場面が参照している画像は上書きせず、参照数が0になってから再利用します。</p>
 <div class="line-links">${out(repo+'/blob/main/source/sushi/Performance/Replay_Results_JP.md',"測定条件と検証結果")}${csvLink("Captures","計測CSV")}${csvLink("Tests","検査CSV")}</div></div>
 <div><table><caption>現行版の再検証（非VR）</caption><tbody><tr><td>記録枚数（各試行）</td><td>434 / 434枚</td></tr><tr><td>3回プレイ後の残存画像</td><td>0枚</td></tr></tbody></table><p class="fine">Windows開発ビルドで開始後3.0〜89.8秒を3回測定。連続プレイは別の自動検証で確認しました。</p></div></div></details>
 <details class="report"><summary>画像の追加に失敗した場合の処理（例外を意図的に発生）</summary>
 <div class="measure"><div><p>新しい候補は、成功直後の1枚を保存できてから元の場面と入れ替えます。</p>
 <p>テストでは画像を追加する処理で意図的に例外を発生させ、元の場面が残るか、画像の参照数が正しく戻るかを確認しました。</p>
 <div class="line-links">${seeCode("HighlightSelector.cs",61)}${seeCode("HighlightClip.cs")}</div></div>
 <div><table><caption>記録失敗時の自動検証（非VR）</caption><thead><tr><th>観測項目</th><th>対策前</th><th>対策後</th></tr></thead><tbody><tr><td>1枚目の失敗後に<br>保持できた場面</td><td>2 / 3</td><td>3 / 3</td></tr><tr><td>20回連続失敗後の<br>未使用画像</td><td>20枚</td><td>0枚</td></tr></tbody></table><p class="fine">元の場面はゲーム終了時、未使用画像は結果画面への移行時に確認しました。</p></div></div></details>`;
}
function sources(k){
 const count=files[k].length;
 const row=f=>`<button class="file" data-src="${f.name}" data-row="${f.line}"><b>${f.name}</b><span>${f.desc}</span></button>`;
 return `<section class="section source" id="${k}-source"><div class="source-head"><h2>ソースコード</h2><div class="line-links"><a class="tlink" href="${links[k].sourceZip}" download="${links[k].zip}">C# ${k==='cup'?12:18}ファイルを保存（ZIP）</a>${out(links[k].git,"README・担当範囲")}</div></div>
 ${files[k].slice(0,3).map(row).join('')}
 <details class="more"><summary><span class="expand">ほかの${count-3}ファイルを表示</span><span class="fold">一覧を閉じる</span></summary>${files[k].slice(3).map(row).join('')}</details>
 ${k==="cup"?`<div class="additional"><span>デバイス側のコード<span class=nowrap>（ZIPの収録対象外）</span></span>${seeCode(firmware.name)}</div>`:""}</section>`;
}
let currentGame="",sceneNo=0,pictureNo=0;
function showWork(k){
 const p=projects[k],other=k==="cup"?"sushi":"cup";
 $("#work").innerHTML=`<section class="dark"><div class="frame">
 <header class="workhead"><a class="by" href="#works"><b>沈 周用</b><span>ゲームプログラマー志望</span></a>
 <nav aria-label="作品一覧と詳細"><a href="#works">作品一覧</a><a href="#cup" ${k==='cup'?'aria-current="page"':''}>こぼさない一歩</a><a href="#sushi" ${k==='sushi'?'aria-current="page"':''}>VR寿司弾丸</a></nav></header>
 <section class="game-intro" aria-label="ゲーム紹介">
 <button class="preview" data-play="${k}" aria-label="${p.title}のプレイ動画 ${p.time}">${photo(p.cover,coverAlt(p),k)}<span>${ic("play")}</span></button>
 <div><h1>${p.title}</h1><p>${p.intro}</p></div>
 </section>
 <div class="theatre"><div id="media"></div><div id="story" aria-live="polite"></div></div>
 <nav class="scenes" aria-label="実装の工夫">
 ${p.scenes.map((s,i)=>`<button data-scene="${i}">${photo(s.pictures[s.start||0],'')}<span>${s.tag}</span></button>`).join("")}
 </nav>
 <div class="dark-links">${movie(k,0,'プレイ動画　'+p.time)}${pdf(k)}<a class="tlink" href="#${k}-source">ソースコード</a>${launchButton(k)}</div>
 </div></section>
 <div class="frame docs"><section class="overview section"><div><h2>制作情報</h2><p class="muted">${p.label}<br><span>${p.date}</span></p></div>${people(k)}</section>
 <section class="section verify"><h2>検証記録</h2>${records(k)}</section>
 ${sources(k)}
 <footer><a href="#works" class="tlink">作品一覧</a><button class="tlink" data-info>制作環境・クレジット</button><a href="#${other}" class="tlink">${projects[other].title}</a></footer></div>`;
 currentGame=k;choose(0);
}
function displayFrame(i){
 const scene=projects[currentGame].scenes[sceneNo];pictureNo=i;
 const source=scene.pictures[i];const im=$('#large');
 im.src=images[source];im.alt=scene.alt+(scene.grip?"　"+(i+1)+"/3":"")+(scene.steps?'　'+scene.steps[i]:'');
 $$('[data-still]').forEach((btn,j)=>btn.setAttribute('aria-pressed',String(j===i)));
}
// Replay_Tests.csv の FULL-02（作品説明書 v3.2 掲載時）。各時刻は成功した瞬間で、保存区間の始点は3秒前。
function replayTimeline(){
 const total=90, times=[26.5,40.5,86.5], before=3, after=2;
 const pct=t=>(t/total*100).toFixed(5)+'%';
 const clips=times.map(t=>`<span class="piece" style="left:${pct(t-before)};width:${pct(before+after)}"><i></i></span>`).join('');
 const labels=times.map(t=>`<span style="left:${pct(t)}">${t}</span>`).join('');
 return `<figure class="timeline">
   <figcaption>前半の2場面も再生<span>自動プレイ例・非VR</span></figcaption>
   <div class="timeplot" role="img" aria-label="従来の再生範囲は65秒から90秒までの25秒間。改修後は${times.join("秒、")}秒の成功前3秒と直後2秒をそれぞれ再生。">
    <div aria-hidden="true" class="timeaxis"><span>0秒</span><span style="left:${pct(65)}">65秒</span><span>90秒</span></div>
    <span aria-hidden="true" class="series">従来</span>
    <div aria-hidden="true" class="timebar old"><span style="left:${pct(65)}"></span></div>
    <span aria-hidden="true" class="series">改修後</span>
    <div aria-hidden="true" class="timebar selected">${clips}</div>
    <span aria-hidden="true" class="series seconds">時刻（秒）</span>
    <div aria-hidden="true" class="times">${labels}</div>
   </div>
 </figure>`;
}

function choose(i){
 sceneNo=i;
 const k=currentGame,p=projects[k],s=p.scenes[i];
 $$("[data-scene]").forEach((e,j)=>e.setAttribute('aria-pressed',String(i===j)));
 $("#media").classList.toggle("grip",!!s.grip);
 $("#story").classList.toggle("replay",!!s.timeline);
 // サムネイルの順序にかかわらず、表紙と持ち方の調整には従来の表示枠を使う。
 const coverLayout=s.grip||s.pictures.includes(p.cover);
 $("#media").innerHTML=`<button data-enlarge class="big${coverLayout?' still0':''}" aria-label="画像を拡大"><img id="large" alt=""><span class="lens"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M9 4H4v5M15 4h5v5M4 15v5h5M20 15v5h-5"/></svg></span></button>${s.steps?`<div class="strip">${s.steps.map((label,j)=>`<button data-still="${j}">${label}</button>`).join('')}</div>`:''}`;
 $("#story").innerHTML=`<div class="topic">${s.tag}</div><h2>${s.title}</h2><p>${s.text}</p><p class="details">${s.note}</p>${s.timeline?replayTimeline():""}<div class="scene-extra">${s.sample?seeCode(s.sample,s.line):''}${s.sec!==undefined?movie(k,s.sec,clip(s.sec)+' から見る'):pdf(k,s.page)}</div>`;
 displayFrame(s.start||0);
}
const modal=$("#modal"),content=$("#content");
function pop(title,mode,html){
 $("#dialog-title").textContent=title;
 modal.className=mode;content.innerHTML=html;modal.showModal();content.scrollTop=0;
}
function setup(k){
 if(!links[k]?.exe)return;
 const p=projects[k];
 pop(p.title,"dtext",`<h3>Windows x64 版</h3>
 ${k==="sushi"?`<p>SteamVR対応のヘッドセットとコントローラー2台が必要です。</p>
 <p>ZIPファイルをすべて展開し、機器を接続してSteamVRを起動してから <code>${p.filename}</code> を実行してください。</p>
 <p class="fine">2027年1月2日版。ハイライトリプレイに対応しています。<br>非VR環境で自動検証を行いました。VR実機での動作は未確認です。</p>`:`<p>ZIPファイルを展開し、フォルダー内の <code>${p.filename}</code> を実行してください。</p>
 <p>専用カップがない場合は「スタート」で「チュートリアル」を開き、「持ち方の調整」で「キーボード操作」を選びます。</p>
 <dl class="record"><div><dt>方向キー</dt><dd>カップを傾けてバランスを取る</dd></div><div><dt>A / D</dt><dd>左折 / 右折</dd></div><div><dt>Esc</dt><dd>一時停止</dd></div></dl>`}
 <a class="download" href="${links[k].exe}">${ic('download')}ダウンロード（ZIP・${p.size} MB）</a>`);
}
function play(k,pos){
 const p=projects[k],url=links[k].mp4;
 pop(p.title+"　プレイ動画","dvideo",`<video controls playsinline preload="metadata" aria-label="${p.title}" poster="${images[p.cover]}"></video>
 <p id="notice" hidden>動画を読み込めませんでした。接続を確認して、下のリンクからご覧ください。</p>
 ${k==="sushi"?'<p class="remote fine">ハイライト導入前のプレイ映像です。</p>':''}
 <div class="chapters">${p.chapters.map(([t,n])=>`<button data-seek="${t}"><time>${clip(t)}</time>${n}</button>`).join("")}</div>
 <div class="remote">${out(url+'#t='+pos,"動画を別のタブで開く")}</div>`);
 const v=$("video");
 v.addEventListener("error",()=>{if(v.hasAttribute("src"))$("#notice").hidden=false});
 v.addEventListener("timeupdate",()=>{const n=p.chapters.reduce((a,[t],i)=>v.currentTime>=t?i:a,0);$$("[data-seek]").forEach((b,j)=>b.setAttribute('aria-pressed',String(j===n)))});
 v.src=url;seek(pos);
}
function seek(pos){
 const v=$("video");v.currentTime=pos;v.play().catch(()=>{});
}
async function openFile(name,n){
 const f=codeFile(name);
 pop(name,"dcode",`<p class="blurb">${f.desc}</p><pre tabindex="0" aria-label="${f.name} ソースコード"></pre><div class="codebar"><button data-target="${n}" class="tlink">${n}行目に戻る</button><a class="tlink" id="local-code" download="${f.name}">保存</a>${out(repo+'/blob/main/'+f.path+'#L'+n,"GitHubで見る")}</div>`);
 const pre=content.querySelector("pre");
 const url=f.path+"?v="+f.version;
 $("#local-code").href=url;
 pre.textContent="読み込み中…";
 try{
  const response=await fetch(url);
  if(!response.ok || response.headers.get('content-type')?.includes("text/html"))throw new Error(f.path);
  const text=await response.text();
  // 読み込み中に別のファイルへ移った場合は、新しい表示を上書きしない。
  if(!pre.isConnected)return;
  const rows=text.split(/\r?\n/).map((line,i)=>{
  const r=document.createElement('span'),j=document.createElement('i');j.textContent=i+1;j.setAttribute('aria-hidden','true');r.append(j,line||' ');
  if(i+1===n)r.className="mark";else if(line.trim().startsWith('//'))r.className="comment";
  return r;
  });
  pre.replaceChildren(...rows);
  locateLine();
 }catch{
  if(pre.isConnected)pre.textContent="コードを読み込めませんでした。下の「GitHubで見る」からご確認ください。";
 }
}
function locateLine(){const pre=$("pre");const mark=pre?.querySelector('.mark');if(!mark)return;pre.scrollTop=mark.offsetTop-78;pre.scrollLeft=0}
function profile(){pop("プロフィール","dtext",`<h3>沈 周用　<span class="roman">Sim Juyong</span></h3><p>東海大学 情報理工学部 情報メディア学科<br>小坂研究室　2027年卒業予定</p><p>センサーの数値と手元の感覚を照らし合わせ、操作感を調整するのが得意です。初めて遊ぶ人も迷わず操作できるUIを提案し、実装したいです。</p><dl class="record">
 <div><dt>ゲーム開発</dt><dd>Unity、C#、SteamVR</dd></div>
 <div><dt>デバイス制御</dt><dd>Arduino、C/C++、ATOM Matrix、UDP通信</dd></div>
 <div><dt>開発ツール</dt><dd>Git、GitHub、Visual Studio、VS Code</dd></div>
 <div><dt>授業・個人学習</dt><dd>C、C++、Python</dd></div></dl>
 <div class="line-links">${out(repo,"GitHubで作品を見る")}</div>`)}
function info(){pop("制作環境・クレジット","dtext",`<h3>こぼさない一歩</h3>${people('cup')}<p class="fine">生成AIの利用　改善案の検討、コードの作成・修正・検証の補助、資料作成</p><h3>VR寿司弾丸</h3>${people('sushi')}<p class="fine">寿司の3Dモデルには「${out("https://assetstore.unity.com/packages/3d/props/food/gastro-sushi-food-pack-free-by-yaro-team-266512","GASTRO: Sushi Food Pack FREE")}」を使用し、客などの人物には${out("https://www.mixamo.com/","Mixamo")}のモデルを使用しました。その他の3Dモデルはチームで制作し、効果音・音声はVeoで生成しました。</p><h3>ハイライトの設計と生成AIの利用</h3><p class="fine">序盤の成功も投げる動作から見返せるように、記録範囲を成功前3秒・成功後2秒に決めました。場面が重なるときは、終了間際の提供などを優先します。</p><p class="fine">ChatGPTで要件を整理し、Claude CodeとUnity MCPを使ってコードとテストを生成しました。完成後の注文・得点処理の改修や資料作成にも生成AIを使いました。自動検証と計測は非VR環境で行いました。</p>`)}
function route(){
 // 応募書類などで共有した旧ページのリンクにも対応する。
 const hash=location.hash.slice(1);
 const dest=hash==="tech"||hash==="tremor"?"cup":hash==="tremor-play-video"?"cup-video":hash;
 const k=dest.split('-')[0];
 const detail=Object.hasOwn(projects,k);
 $("#home").hidden=detail;$("#work").hidden=!detail;
 if(modal.open)modal.close();
 if(detail && currentGame!==k)showWork(k);
 else if(dest==="cup-device"||dest==="cup-tech"||dest==="sushi-tech"||dest==="sushi")choose(0);
 document.title=detail?projects[k].title+" ｜ 沈 周用":"沈 周用 ｜ ゲーム制作ポートフォリオ";
 if(dest==="sushi-replay")choose(projects.sushi.scenes.findIndex(s=>s.timeline));
 const focus=detail?$("#work"):$("#home");
 if(detail&&dest.endsWith('-source')){const area=document.getElementById(k+'-source');area.scrollIntoView();area.tabIndex=-1;area.focus({preventScroll:true})}
 else {window.scrollTo(0,0);focus.tabIndex=-1;if(dest)focus.focus({preventScroll:true})}
 if(dest==="skills"||dest==="about")profile();
 if(detail&&dest===k+"-download"&&links[k].exe)setup(k);
 if(detail&&dest===k+"-video")play(k,0);
}
window.addEventListener("hashchange",route);
document.addEventListener("click",ev=>{
 const a=ev.target.closest('a,button');if(!a)return;
 if(a.hash&&a.getAttribute('href')===location.hash){ev.preventDefault();route();return}
 const d=a.dataset;
 if(d.play)play(d.play,Number(d.time)||0);
 else if(d.win)setup(d.win);
 else if(d.seek!==undefined)seek(+d.seek);
 else if(d.src)openFile(d.src,Number(d.row));
 else if(d.target)locateLine();
 else if(d.scene!==undefined)choose(+d.scene);
 else if(d.still!==undefined)displayFrame(+d.still);
 else if("profile" in d)profile();
 else if("info" in d)info();
 else if("enlarge" in d){const im=$('#large');pop(projects[currentGame].title+"　"+projects[currentGame].scenes[sceneNo].tag,"dimage","");content.append(im.cloneNode());content.lastChild.removeAttribute("id")}
 else if(a.id==="dismiss")modal.close()
});
modal.addEventListener("click",e=>{if(e.target===modal){let r=modal.getBoundingClientRect(); if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)modal.close()}});
modal.addEventListener("close",()=>{
 if(modal.open)return;
 const video=$("video");if(video){video.pause();video.removeAttribute("src");video.load()}
 content.replaceChildren()
});
route();
