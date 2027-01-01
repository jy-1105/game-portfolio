# VR寿司弾丸

東海大学　沈 周用　／　[作品説明書 v3.2](https://jy-1105.github.io/game-portfolio/docs/sushi.pdf?v=decf5b8a) の付属資料

注文に合わせて寿司を握り、カウンター越しに投げて届ける90秒のVRゲームです。

| 項目 | 内容 |
|---|---|
| 制作期間・体制 | 2025年12月（約1か月）／3名（プログラマー2名） |
| 開発環境 | Unity 2022.3（C#）／SteamVR Plugin |
| 動作環境 | Windows x64／SteamVR対応HMDとコントローラー2台 |

## 公開資料

| ファイル | 内容 |
|---|---|
| [VR-Sushi-Dangan-Windows-x64.zip](https://github.com/jy-1105/game-portfolio/releases/download/sushi-windows-2027-01-02/VR-Sushi-Dangan-Windows-x64.zip) | 実行ファイル。操作と起動方法は同梱の「はじめに.txt」 |
| [VR-Sushi-Dangan-SelectedSource.zip](https://jy-1105.github.io/game-portfolio/docs/VR-Sushi-Dangan-SelectedSource.zip?v=5570cce0) | コード閲覧用の抜粋（C# 18ファイル）。最初に読むコードは[同梱の README.md](SelectedSource.md) |
| [測定結果と自動検証](Performance/Replay_Results_JP.md) | リプレイの記録性能と自動検証の結果 |

## 担当範囲

- **制作時の担当**　注文UI・着席処理・提供判定・タイマー
- **完成後の個人改修**　ハイライトの仕様設計（記録範囲と選定条件）、画像管理の改善、ハイスコア判定の修正
- **他のメンバーの実装**　寿司を握って投げる操作、録画機能の原型

リプレイの分担は次のとおりです。

- 他のメンバーが実装した録画機能に、成功場面を最大3つ選び、発生順に再生する仕組みを加えました。
- 他のメンバーが実装した録画機能を私が改良し、ハイライト選出時の画像コピーを省きました。

## 実行方法

1. `VR-Sushi-Dangan-Windows-x64.zip` をすべて展開します。
2. HMDとコントローラー2台を接続し、SteamVRを起動します。
3. `New Sushi Master.exe` を起動します（制作時の名称のままです）。

つかむ操作はトリガーまたはグリップです。つかんだまま腕を振り、離すと投げます。
一時停止は、VIVEでは左手のメニューボタン、Meta Quest（Touch）では左手のY、Valve Indexでは左手のBです。
操作は入力設定とコードを照合して記載しました。

## 作品説明書とソースの対応

[最初に読むコード3件と選抜18件の担当区間](SelectedSource.md)

| ページ | 内容 | 主なソース |
|---|---|---|
| 4 注文表示 | 客の頭上に注文と残り時間を表示 | [`HeadUIFollower.LateUpdate`](Assets/_Project/Scripts/Customer/HeadUIFollower.cs#L37)、[`CustomerOrderView`](Assets/_Project/Scripts/Customer/CustomerOrderView.cs#L31) |
| 5 提供判定 | 寿司1貫につき判定は一度。誤配後も同じ注文が続く | [`SushiThrowable.TryDeliverTo`](Assets/_Project/Scripts/Gameplay/SushiThrowable.cs#L177)、[`CustomerOrderWithTimer.ReceiveSushi`](Assets/_Project/Scripts/Customer/CustomerOrderWithTimer.cs#L127) |
| 6 ハイライト | 直前3秒と直後2秒を記録し、最大3場面を選定 | [`ReplayRecorder`](Assets/_Project/Scripts/Managers/ReplayRecorder.cs#L98)、[`HighlightDetector`](Assets/_Project/Scripts/Managers/HighlightDetector.cs#L60)、[`HighlightSelector`](Assets/_Project/Scripts/Managers/HighlightSelector.cs#L128) |
| 7 画像管理 | 参照数による共有と、追加失敗時の復元 | [`HighlightClip.AddFrame`](Assets/_Project/Scripts/Managers/HighlightClip.cs#L56)、[`ReplayFramePool`](Assets/_Project/Scripts/Managers/ReplayFramePool.cs#L29) |

6ページの「プレイの一例」は、非VR環境での自動プレイによる検証の一例です。すべてのプレイで同じ場面が選ばれるわけではありません。

<a id="measurement"></a>

## 動作確認と制約

[ハイライトの記録性能と例外処理の検証](Performance/Replay_Results_JP.md)

- 今回の改修版はVR実機での動作確認を行っていません。性能測定は非VR環境で実施しました。
- 自動検証は、提出用と同じゲームコードに検証用の処理を加えた、非VRの開発ビルドで行いました。
- 一時停止ボタンの初期割り当てがあるのは、上の3機種だけです。
- プレイの開始直後や終了間際の成功では、ハイライトが5秒より短くなることがあります。

## 生成AIの利用

生成AIの利用　改修コード・検証・資料作成

## クレジット

- SteamVR Plugin・OpenVR XR Plugin（Valve Corporation）、Json.NET（James Newton-King）
- SU3DJPFont／M+ FONTS（M+ FONTS PROJECT）、Liberation Sans、ByteBounce（IgorOvsyannykov）
- Cartoon FX Remaster Free（JMO Assets）、Kino Bloom、GASTRO Sushi Food Pack FREE
- BGM「大混乱！？」（DOVA-SYNDROME 配布）、「ichi -市-」（SHWフリーBGM）

ライセンス文は実行ファイルのZIPにある `Licenses` フォルダーに収録しています。
上記以外の一部の効果音・音声・3Dモデルは、プロジェクト内に配布元の記録が残っていません。
