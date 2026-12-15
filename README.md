# 沈 周用　ゲーム制作ポートフォリオ

東海大学 情報理工学部 情報メディア学科　2027年卒業予定  
ゲームプログラマーを志望しています。プレイヤーの操作、UI、ゲーム進行に関わる実装に取り組んでいます。

**[ポートフォリオを開く](https://jy-1105.github.io/game-portfolio/)**

## 作品とソースコード

| 作品 | プレイ動画 | 作品説明書 | 公開コード | Windows版 |
| --- | --- | --- | --- | --- |
| [こぼさない一歩](https://jy-1105.github.io/game-portfolio/#cup-tech)　個人制作・卒業研究 | [1分43秒](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d) | [PDF 11ページ](docs/cup.pdf) | [全187件・主な実装8件](source/cup/) | [ZIP・約260 MB](https://github.com/jy-1105/game-portfolio/releases/download/windows-2026-12-15/Kobosanai-Ippo-Windows.zip) |
| [VR寿司弾丸](https://jy-1105.github.io/game-portfolio/#sushi-tech)　3名でのチーム制作 | [57秒](https://jy-1105.github.io/game-portfolio/media/sushi.mp4) | [PDF 9ページ](docs/sushi.pdf) | [全40件・主な実装7件](source/sushi/) | [ZIP・約148 MB](https://github.com/jy-1105/game-portfolio/releases/download/windows-2026-12-15/VR-Sushi-Dangan-Windows.zip) |

### ソースコードのダウンロード

| 作品 | 代表コード | 公開コード一式 |
| --- | --- | --- |
| こぼさない一歩 | [8件・ZIP](https://jy-1105.github.io/game-portfolio/downloads/Kobosanai-Ippo-SelectedSource.zip) | [187件・ZIP](https://jy-1105.github.io/game-portfolio/downloads/Kobosanai-Ippo-AllSource.zip) |
| VR寿司弾丸 | [7件・ZIP](https://jy-1105.github.io/game-portfolio/downloads/VR-Sushi-Dangan-SelectedSource.zip) | [40件・ZIP](https://jy-1105.github.io/game-portfolio/downloads/VR-Sushi-Dangan-AllSource.zip) |

代表コードには、各作品の説明書で紹介している主な処理を収録しています。各ZIPのREADMEに担当範囲と該当箇所をまとめました。

### Windows版の起動方法

ZIPファイルをすべて展開し、フォルダー内の実行ファイルを開いてください。実行ファイルと同梱のデータは同じフォルダー構成のままお使いください。

- **こぼさない一歩**　`cup.exe` を起動します。専用カップがない場合は、持ち方の調整画面で「キーボード操作」を選択してください。矢印キーでカップを傾け、A・Dキーで進行方向を変えます。専用カップを使ったプレイの様子は、[プレイ動画（1分43秒）](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d)でご覧いただけます。
- **VR寿司弾丸**　SteamVRと対応VR機器を準備し、`New Sushi Master.exe` を起動します。機器がない場合は、上の表からプレイ動画をご覧いただけます。

### こぼさない一歩

卒業研究「カップ型デバイスを用いた手の震えを伴う水運びゲームの制作」

実物のカップで水を運ぶゲームです。持ち方によって操作の向きがずれないように、プレイヤーが画面に向けて傾けた方向を「前」として記録します。企画、デバイスの製作、ゲームの実装を担当しました。

- [握り方に合わせて基準軸を設定](source/cup/Assets/Scripts/Device/CupGripCalibration.cs#L28)
- [方向転換後の水の減少と成否判定](source/cup/Assets/Scripts/Gameplay/Cup/CupCorrectionJudge.cs#L124)
- [手の震えと水の流出を振動で表現](source/cup/Firmware/CupDeviceController/CupDeviceController.ino#L302)

### VR寿司弾丸

寿司を握り、注文したお客さんに投げて届けるVR接客アクションです。注文アイコンを頭上に表示する仕組みを提案・実装し、客の着席や注文の正誤判定を担当しました。ゲーム全体（90秒）と注文ごとのタイマーも私が実装しました。完成後、個人でリプレイの録画処理などを改修しました。

- [チーム制作時の担当と個人改修の範囲](source/sushi/README.md)
- [頭上の注文パネルの追従](source/sushi/Assets/Scripts/Customer/HeadUIFollower.cs#L41)　／　[注文アイコンと残り時間の表示](source/sushi/Assets/Scripts/Customer/CustomerOrderView.cs#L31)
- [誤配のあとも注文を受け付ける処理](source/sushi/Assets/Scripts/Customer/CustomerOrderWithTimer.cs#L122)
- [GPU上での画像縮小と保存枠の再利用](source/sushi/Assets/Scripts/Managers/ReplayRecorder.cs#L43)

## 収録範囲

ゲームの開発コードを閲覧用に公開しています。チーム作品にはメンバーが実装したファイルも含みます。Unityのシーンやモデル、外部パッケージ、プロジェクト設定などは含まれていないため、このリポジトリ単体ではゲームをビルドできません。

WebページはGitHub Pagesで公開しています。Webページのデザインと実装に生成AIを利用しています。
