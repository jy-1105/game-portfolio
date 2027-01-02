# 沈 周用　ゲーム制作ポートフォリオ

東海大学 情報理工学部 情報メディア学科　2027年卒業予定  
ゲームプログラマーを志望しています。プレイヤーの手の動きや視線に着目し、操作とUIを設計・実装しています。

**[ポートフォリオを開く](https://jy-1105.github.io/game-portfolio/)**

## 作品とソースコード

| 作品 | プレイ動画 | 作品説明書 | 公開コード | Windows版 |
| --- | --- | --- | --- | --- |
| [こぼさない一歩](https://jy-1105.github.io/game-portfolio/#cup-tech)　個人制作・卒業研究 | [1分43秒](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d) | [PDF・7ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df) | [主要コードとファームウェア](source/cup/)・[C# 12件のZIP](https://jy-1105.github.io/game-portfolio/docs/Kobosanai-Ippo-SelectedSource.zip?v=b677c11f) | [x64 ZIP・約256 MB](https://github.com/jy-1105/game-portfolio/releases/download/cup-windows-2026-12-27/Kobosanai-Ippo-Windows-x64.zip) |
| [VR寿司弾丸](https://jy-1105.github.io/game-portfolio/#sushi-tech)　3名でのチーム制作 | [57秒](https://jy-1105.github.io/game-portfolio/media/sushi.mp4) | [PDF v3.2・7ページ](https://jy-1105.github.io/game-portfolio/docs/sushi.pdf?v=0019df6c) | [主要コード](source/sushi/)・[C# 18件のZIP](https://jy-1105.github.io/game-portfolio/docs/VR-Sushi-Dangan-SelectedSource.zip?v=39ba5c18) | [x64 ZIP・約146 MB](https://github.com/jy-1105/game-portfolio/releases/download/sushi-windows-2027-01-02/VR-Sushi-Dangan-Windows-x64.zip) |

### Windows版の起動方法

ZIPファイルをすべて展開し、フォルダー内の実行ファイルを開いてください。実行ファイルと同梱のデータは同じフォルダー構成のままお使いください。

- **こぼさない一歩**　`Kobosanai-Ippo.exe` を起動します。専用デバイスがない場合は「スタート」→「チュートリアル」→「持ち方の調整」→「キーボード操作」を選んでください。方向キーでカップの傾きを調整し、A・Dキーで左右に曲がります。Escキーで一時停止します。専用カップを使ったプレイの様子は、[プレイ動画（1分43秒）](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d)でご覧いただけます。
- **VR寿司弾丸**　対応HMDとコントローラー2台を接続し、SteamVRを起動してから `New Sushi Master.exe` を開きます。1月2日版はハイライトに対応しています。動画は導入前のものです。

### こぼさない一歩

卒業研究「カップ型デバイスを用いた手の震えを伴う水運びゲームの制作」

振動するカップ型デバイスを傾け、画面のカップを立て直しながら水を運びます。2026年6月から12月にかけて、企画、ゲーム実装、デバイス製作、マイコン制御を一人で担当しました。生成AIは、改善案の検討、コードの作成・修正・検証の補助、資料作成に利用しました。

- [BGMの事前読み込みで操作開始時の負荷を軽減](source/cup/Assets/Scripts/Audio/BackgroundMusicController.cs#L79-L80)（自宅ステージでの操作開始前後の最大フレーム時間 92.4 → 8.2 ms、模擬入力で各3回の中央値）
- [持ち方に合わせて操作の基準軸を設定](source/cup/Assets/Scripts/Device/CupGripCalibration.cs#L46-L49)（実物のカップで検証し、全25通りで判定方向が一致）
- [手の震えと水の流れを振動で表現](source/cup/Firmware/CupDeviceController/CupDeviceController.ino#L328-L342)（デバイス側の参考コード）
- [方向キーを切り替えてカップを立て直す](source/cup/Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs#L102-L151)（Windows版では水平から11°以内で操作した時間が合計0.5秒に達すると成功）

### VR寿司弾丸

客の頭上に注文を表示するUIを提案・実装し、客の着席、注文と寿司の照合、ゲーム全体と注文ごとのタイマーを担当しました。

完成後の個人改修（2026年9月〜2027年1月）では、他のメンバーが実装した録画機能を見直しました。序盤の成功も投げる動作から見返せるよう、[記録範囲と選定条件を設計](source/sushi/README.md#replay-design)し、実装には生成AIを活用しました。

- [担当範囲・生成AIの利用・使用素材](source/sushi/README.md)　／　[主要コード18ファイルの読みどころ](source/sushi/SelectedSource.md)
- [リプレイの例](https://jy-1105.github.io/game-portfolio/#sushi-replay)　／　[成功前3秒を保持するリングバッファ](source/sushi/Assets/_Project/Scripts/Managers/ReplayRingBuffer.cs#L41)　／　[優先度と時間の重なりによる場面の選定](source/sushi/Assets/_Project/Scripts/Managers/HighlightSelector.cs#L128)
- [記録に失敗しても元の場面を残す処理](source/sushi/Assets/_Project/Scripts/Managers/HighlightSelector.cs#L61-L76)　／　[画像の追加に失敗したときの参照数の復元](source/sushi/Assets/_Project/Scripts/Managers/HighlightClip.cs#L56)　／　[参照数が0になった画像の再利用](source/sushi/Assets/_Project/Scripts/Managers/ReplayFramePool.cs#L29)
- [頭上の注文パネルの追従](source/sushi/Assets/_Project/Scripts/Customer/HeadUIFollower.cs#L37)　／　[寿司1貫につき一度だけの提供判定](source/sushi/Assets/_Project/Scripts/Gameplay/SushiThrowable.cs#L177)
- [非VR環境での測定結果・自動検証](source/sushi/Performance/Replay_Results_JP.md)

## 収録範囲

「こぼさない一歩」は本編から抜粋したC# 12ファイルとデバイス用ファームウェアを、「VR寿司弾丸」はC# 18ファイルを公開しています。チーム作品にはメンバーが実装したファイルも含みます。Unityのシーンやモデル、外部パッケージ、プロジェクト設定などは含まれていないため、このリポジトリ単体ではゲームをビルドできません。

WebページはGitHub Pagesで公開しています。Webページのデザインと実装に生成AIを利用しています。
