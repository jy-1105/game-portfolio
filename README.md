# 沈 周用　ゲーム制作ポートフォリオ

東海大学 情報理工学部 情報メディア学科　2027年卒業予定  
ゲームプログラマーを志望しています。プレイヤーの操作、UI、ゲーム進行に関わる実装に取り組んでいます。

**[ポートフォリオを開く](https://jy-1105.github.io/game-portfolio/)**

## 作品とソースコード

| 作品 | プレイ動画 | 作品説明書 | 公開コード | Windows版 |
| --- | --- | --- | --- | --- |
| [こぼさない一歩](https://jy-1105.github.io/game-portfolio/#cup-tech)　個人制作・卒業研究 | [1分43秒](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d) | [PDF v9.1・7ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297) | [主要コード](source/cup/)・[C# 12件のZIP](https://jy-1105.github.io/game-portfolio/docs/Kobosanai-Ippo-SelectedSource.zip) | [x64 ZIP・約256 MB](https://github.com/jy-1105/game-portfolio/releases/download/cup-windows-2026-12-27/Kobosanai-Ippo-Windows-x64.zip) |
| [VR寿司弾丸](https://jy-1105.github.io/game-portfolio/#sushi-tech)　3名でのチーム制作 | [57秒](https://jy-1105.github.io/game-portfolio/media/sushi.mp4) | [PDF v2.1・7ページ](https://jy-1105.github.io/game-portfolio/docs/sushi.pdf?v=43e98383) | [主要コード](source/sushi/)・[C# 9件のZIP](https://jy-1105.github.io/game-portfolio/docs/VR-Sushi-Dangan-SelectedSource.zip) | [x64 ZIP・約145 MB](https://github.com/jy-1105/game-portfolio/releases/download/sushi-windows-2026-12-30/VR-Sushi-Dangan-Windows-x64.zip) |

### Windows版の起動方法

ZIPファイルをすべて展開し、フォルダー内の実行ファイルを開いてください。実行ファイルと同梱のデータは同じフォルダー構成のままお使いください。

- **こぼさない一歩**　`Kobosanai-Ippo.exe` を起動します。専用デバイスがない場合は「スタート」→「チュートリアル」→「持ち方の調整」→「キーボード操作」を選んでください。方向キーでカップの傾きを調整し、A・Dキーで左右に曲がります。専用カップを使ったプレイの様子は、[プレイ動画（1分43秒）](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d)でご覧いただけます。
- **VR寿司弾丸**　対応HMDとコントローラー2台を接続してSteamVRを起動し、`New Sushi Master.exe` を起動します。この版のHMDでの動作は未確認です。機器がない場合は、上の表からプレイ動画をご覧いただけます。

### こぼさない一歩

卒業研究「カップ型デバイスを用いた手の震えを伴う水運びゲームの制作」

振動するカップ型デバイスを傾け、画面のカップを立て直しながら水を運びます。2026年6月から12月にかけて、企画、ゲーム実装、デバイス製作、マイコン制御を一人で担当しました。

- [持ち方に合わせて操作の基準軸を設定](source/cup/Assets/Scripts/Device/CupGripCalibration.cs#L46-L49)
- [手の震えと水の流れを振動で表現](source/cup/Firmware/CupDeviceController/CupDeviceController.ino#L328-L342)（デバイス側の参考コード）
- [方向キーを押す時間でカップの傾きを調整](source/cup/Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs#L102)
- [BGMの事前読み込みで操作開始時の負荷を軽減](source/cup/Assets/Scripts/Audio/BackgroundMusicController.cs#L79-L80)

### VR寿司弾丸

寿司を握り、注文したお客さんに投げて届けるVR接客アクションです。注文アイコンを頭上に表示する仕組みを提案・実装し、客の着席や注文の正誤判定を担当しました。ゲーム全体（90秒）と注文ごとのタイマーも私が実装しました。完成後、個人でリプレイの録画処理とハイスコア判定を改修しました。

- [チーム制作時の担当と個人改修の範囲](source/sushi/README.md)
- [頭上の注文パネルの追従](source/sushi/Assets/Scripts/Customer/HeadUIFollower.cs#L41)　／　[注文アイコンと残り時間の表示](source/sushi/Assets/Scripts/Customer/CustomerOrderView.cs#L31)
- [誤配のあとも注文を受け付ける処理](source/sushi/Assets/Scripts/Customer/CustomerOrderWithTimer.cs#L128)
- [GPU上での画像縮小と保存枠の再利用](source/sushi/Assets/Scripts/Managers/ReplayRecorder.cs#L44-L60)
- [配膳時刻までの減点を加点前に反映する処理](source/sushi/Assets/Scripts/Managers/ScoreManager.cs#L89-L98)

リプレイ画像1枚の記録にかかるメインスレッドの呼び出し時間は **6.15 ms → 0.04 ms**、保存画像50枚のメモリ使用量は **791.0 MB → 24.7 MB** でした。非VRのWindows開発ビルドで各方式90秒×3回を測定し、各回の平均呼び出し時間の中央値を比較しました。[測定条件・結果](source/sushi/README.md#measurement)

## 収録範囲

ゲームの開発コードを閲覧用に公開しています。チーム作品にはメンバーが実装したファイルも含みます。Unityのシーンやモデル、外部パッケージ、プロジェクト設定などは含まれていないため、このリポジトリ単体ではゲームをビルドできません。

WebページはGitHub Pagesで公開しています。Webページのデザインと実装に生成AIを利用しています。
