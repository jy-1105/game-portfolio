# VR寿司弾丸

東海大学　沈 周用　／　[作品説明書 v3.2](https://jy-1105.github.io/game-portfolio/docs/sushi.pdf?v=0019df6c) の付属資料

注文に合わせて寿司を握り、カウンター越しに投げて届ける90秒のVRゲームです。

| 項目 | 内容 |
|---|---|
| 制作期間・体制 | 2025年12月（約1か月）／3名（プログラマー2名） |
| 開発環境 | Unity 2022.3（C#）／SteamVR Plugin |
| 動作環境 | Windows x64／SteamVR対応HMDとコントローラー2台 |

## 公開資料

| ファイル | 内容 |
|---|---|
| [Windows x64版（約146 MB）](https://github.com/jy-1105/game-portfolio/releases/download/sushi-windows-2027-01-02/VR-Sushi-Dangan-Windows-x64.zip) | 2027年1月2日版。ハイライトリプレイに対応 |
| [プレイ動画（57秒）](https://jy-1105.github.io/game-portfolio/media/sushi.mp4) | 2026年12月15日版。ハイライト導入前のプレイ映像 |
| [VR-Sushi-Dangan-SelectedSource.zip](https://jy-1105.github.io/game-portfolio/docs/VR-Sushi-Dangan-SelectedSource.zip?v=39ba5c18) | コード閲覧用の抜粋（C# 18ファイル）。最初に読むコードは[同梱の README.md](SelectedSource.md) |
| [測定結果と自動検証](Performance/Replay_Results_JP.md) | リプレイの記録性能と自動検証の結果 |

## 担当範囲

- **制作時の担当**　客の頭上に注文を表示するUIの提案・実装、着席処理、注文と寿司の照合、ゲーム全体と注文ごとのタイマー
- **完成後の個人改修**　2026年9月〜2027年1月（再検証を含む）  
  ハイライトの記録範囲と選定条件の設計、画像管理の改善、ハイスコア判定の修正
- **他のメンバーの実装**　寿司を握って投げる操作、命中を一度だけ扱う処理と録画機能の原型

[ハイライトの設計と生成AIの利用](#replay-design)　／　[リプレイの例を見る](https://jy-1105.github.io/game-portfolio/#sushi-replay)

## 起動と操作

1. Windows版のZIPをすべて展開します。
2. 対応するHMDとコントローラー2台を接続し、SteamVRを起動します。
3. フォルダー構成を変えずに `New Sushi Master.exe` を起動します。

つかむ操作はトリガーまたはグリップです。つかんだまま腕を振り、離すと投げます。
一時停止は、VIVEでは左手のメニューボタン、Meta Quest（Touch）では左手のY、Valve Indexでは左手のBです。
操作は入力設定とコードを照合して記載しました。

## 作品説明書とソースの対応

[最初に読む3ファイルと全18ファイルの担当範囲](SelectedSource.md)

| ページ | 内容 | 主なソース |
|---|---|---|
| 4 注文表示 | 客の頭上に注文と残り時間を表示 | [`HeadUIFollower.LateUpdate`](Assets/_Project/Scripts/Customer/HeadUIFollower.cs#L37)、[`CustomerOrderView`](Assets/_Project/Scripts/Customer/CustomerOrderView.cs#L31) |
| 5 提供判定 | 寿司1貫につき判定は一度。誤配後も同じ注文が続く | [`SushiThrowable.TryDeliverTo`](Assets/_Project/Scripts/Gameplay/SushiThrowable.cs#L177)、[`CustomerOrderWithTimer.ReceiveSushi`](Assets/_Project/Scripts/Customer/CustomerOrderWithTimer.cs#L127) |
| 6 ハイライト | 直前3秒と直後2秒を記録し、最大3場面を選定 | [`ReplayRecorder`](Assets/_Project/Scripts/Managers/ReplayRecorder.cs#L98)、[`HighlightDetector`](Assets/_Project/Scripts/Managers/HighlightDetector.cs#L60)、[`HighlightSelector`](Assets/_Project/Scripts/Managers/HighlightSelector.cs#L128) |
| 7 画像管理 | 参照数による共有と、追加失敗時の復元 | [`HighlightClip.AddFrame`](Assets/_Project/Scripts/Managers/HighlightClip.cs#L56)、[`ReplayFramePool`](Assets/_Project/Scripts/Managers/ReplayFramePool.cs#L29) |

注文の制限時間は、[`timeLimit` の初期値](Assets/_Project/Scripts/Customer/CustomerOrderWithTimer.cs#L31)が45秒、ゲームで使うプレハブの設定が15秒です。誤配しても[注文の期限](Assets/_Project/Scripts/Customer/CustomerOrderWithTimer.cs#L67-L68)は延びません。

6ページの自動プレイ例（非VR）では、26.5秒、40.5秒、86.5秒の3場面を再生しました。従来の再生範囲（65〜90秒）に入るのは最後の1場面だけです。

<a id="measurement"></a>

## 動作確認と制約

[旧版の録画処理の改善と現行版の自動検証](Performance/Replay_Results_JP.md)

- 性能測定と自動検証は、提出版と同じゲームコードを使用した非VR環境の開発ビルドで行いました。改修版のVR実機での動作は未確認です。
- 一時停止ボタンの初期割り当てがあるのは、上の3機種だけです。
- プレイの開始直後や終了間際の成功では、ハイライトが5秒より短くなることがあります。

<a name="ハイライトの仕様と生成aiの利用"></a>
<a name="replay-design"></a>

## ハイライトの設計と生成AIの利用

| 課題 | 設計 |
|---|---|
| 最後の25秒では序盤の成功が残らない | 提供・撃退に成功した時刻を基準に記録 |
| 成功後に録画を始めると投げる動作が映らない | 直近3秒（15枚）を[リングバッファ](Assets/_Project/Scripts/Managers/ReplayRingBuffer.cs)に保持し、成功後の2秒を追加 |
| 成功が続くと映像が重複する | 成功時刻の差が5秒未満なら[優先度の高い場面](Assets/_Project/Scripts/Managers/HighlightSelector.cs)を、同じ優先度なら後の場面を選択 |
| すべての成功を再生すると長くなる | 1場面約5秒、最大3場面に絞って発生順に再生 |

**記録範囲と選定条件は自分で決めました。** ChatGPTで要件を整理し、Claude CodeとUnity MCPでコードとテストを生成しました。完成後の注文処理や得点管理の改修、検証・計測、資料作成にも生成AIを使いました。自動検証と計測は非VR環境で行いました。

[境界値のテスト（SEL-01・02）](Performance/Replay_Tests.csv)　同じ優先度で4.9秒差なら後の場面だけ、5秒差なら両方が残ることを確認しました。

## 使用素材・クレジット

- 寿司の3Dモデル：[GASTRO: Sushi Food Pack FREE by yaro.team](https://assetstore.unity.com/packages/3d/props/food/gastro-sushi-food-pack-free-by-yaro-team-266512)（Unity Asset Store）
- 客などの人物の3Dモデル：[Mixamo](https://www.mixamo.com/)（Adobe）
- その他の3Dモデル：チームで制作
- 効果音・音声：Veoを使用して生成
- SteamVR Plugin・OpenVR XR Plugin（Valve Corporation）、Json.NET（James Newton-King）
- SU3DJPFont／M+ FONTS（M+ FONTS PROJECT）、Liberation Sans、ByteBounce（IgorOvsyannykov）
- Cartoon FX Remaster Free（JMO Assets）、Kino Bloom
- BGM「大混乱！？」（DOVA-SYNDROME 配布）、「ichi -市-」（SHWフリーBGM）
