# こぼさない一歩 ｜ 主要ソースコード

[作品紹介](https://jy-1105.github.io/game-portfolio/#cup-tech)　／　[作品説明書（v9.1・全7ページ）](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297)　／　[主要ソースをダウンロード（C# 12ファイル・ZIP）](https://jy-1105.github.io/game-portfolio/docs/Kobosanai-Ippo-SelectedSource.zip)

振動するカップ型デバイスを傾け、画面のカップを立て直しながら水を運ぶゲームです。キーボードだけでもプレイできます。

2026年6月～12月に卒業研究として個人で制作しました。企画、ゲーム実装、デバイス製作、マイコン制御を担当しました。室内の3Dモデルと水のシェーダーには既存素材を使用しています。

## 作品説明書とコードの対応

| 作品説明書 | 実装 | コード |
| --- | --- | --- |
| [4ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297#page=4) | 持ち方に合わせて前後・左右の軸を求める | [CupGripCalibration.cs](Assets/Scripts/Device/CupGripCalibration.cs#L46-L49) |
| [5ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297#page=5) | 手の震えと水の流れを表す振動を合成する | [CupDeviceController.ino](Firmware/CupDeviceController/CupDeviceController.ino#L328-L342)（参考・ZIP対象外） |
| [6ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297#page=6) | 反対のキーで傾きを抑え、水平を保った時間を判定する | [SteerBalance.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs#L102-L151) |
| [7ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=03c7c297#page=7) | プレイ用とクリア用のBGMを事前に読み込む | [BackgroundMusicController.cs](Assets/Scripts/Audio/BackgroundMusicController.cs#L79-L80) |

## 提出版の抜粋

以下の4項目で紹介するC#ファイル12件とREADMEをZIPに収録しました。コード閲覧用のため、ZIP単体では実行できません。

## 1. 持ち方に合わせた入力補正

センサーの向きは、カップの持ち方によって変わります。センサーの軸をそのまま使うと、前に傾けたつもりでも横に傾くことがあります。そこで、プレイの前に「水平に持つ」「前に傾ける」「水平に戻す」の三つの姿勢を測り、プレイヤーから見た右・前・上の軸を求めます。

- **基準軸の計算** — `TryCreate` は、水平時の重力の向きを「上」とします。前に傾けた姿勢との差から前後の向きを取り出し、外積で「右」と「前」を求めます。傾きが小さすぎて前の向きが決まらない場合や、大きすぎる場合は失敗を返します。
- **傾きの計算** — `MeasureTilt` は、加速度をこの三つの軸に投影し、前後と左右の傾き（度）を返します。
- **サンプルの選別** — `CupGripCalibration.Feed` は、古いデータ、重複したデータ、カップを動かしている間のデータを基準に使いません。

[ImuCalibration.cs](Assets/Scripts/Device/ImuCalibration.cs) は、この結果をプレイ中のカップの傾きに反映します。

## 2. BGM の事前読み込み

ステージの初期化時に、プレイ用とクリア用のBGMに対して`LoadAudioData()`を呼び出し、両方のAudioClipで「Load In Background」を有効にしています。これにより、最初の再生時に集中していた読み込みの負荷を抑えています。

読み込みの要求は `Awake` で一度だけ行い、曲の切り替えとフェードは `Update` で行います。「Load In Background」は音声ファイルのインポート設定なので、本資料のコードには現れません。

## 3. 方向キーで水平を保つ操作

方向キーを押して傾きを戻し、勢いがついたら反対のキーに切り替えます。左右の傾きには←・→、前後の傾きには↑・↓を使います。

- [SteerBalance.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs) — `Move` は、押した向きへカップを動かし続けます。キーを離しても、直前の向きへゆっくり傾き続けます。`Judge` は、水平に近い範囲でキーを操作している時間を合計します。範囲を外れても、短い猶予の間はたまった時間を減らしません。
- [SteerBalanceSettings.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalanceSettings.cs) — 範囲、必要な時間、猶予、動く速さの項目です。実際の値は、チュートリアル・家・病院で共有する設定アセットにあり、コード内の初期値とは異なるものがあります。
- [CupCorrectionJudge.cs](Assets/Scripts/Gameplay/Cup/CupCorrectionJudge.cs) — `StartKeyboardBalance` で開始し、`Evaluate` で成功と時間切れを決めます。設定アセットがない場合に使う以前の操作の分岐も残っていますが、現在の三つのステージでは使用していません。
- [CupInputMode.cs](Assets/Scripts/Device/CupInputMode.cs)、[ImuInputSelector.cs](Assets/Scripts/Device/ImuInputSelector.cs)、[MockImuInputProvider.cs](Assets/Scripts/Device/MockImuInputProvider.cs) — 専用デバイスとキーボードの切り替えと、方向キーの読み取りを行います。

## 4. 給水器の手前で押した旋回キーの予約

「家」では、給水器のすぐ先に部屋の出口があります。出口へ曲がるキーを早めに押しても給水を逃さないよう、入力を一つだけ覚えておき、給水の後に一度だけ曲がります。

1. [AutoRunner90TurnController.cs](Assets/Scripts/Gameplay/Player/AutoRunner90TurnController.cs) の `CheckTurnInput` が A・D キーを読みます。
2. [ChoiceRouteAssist.cs](Assets/Scripts/Stages/Home/ChoiceRouteAssist.cs) の `RequestTurn` が曲がれる交差点を探し、曲がる直前に `turnGate` を呼びます。
3. [CorridorChoicesGameBridge.cs](Assets/Scripts/CorridorChoicesGameBridge.cs) の `CanReserve` が、給水で止まる地点が出口より手前にあるかを調べ、`Reserve` が向きを記録します。給水後、`UpdateReservedTurn` が旋回を一度だけ実行します。

また、`ChoiceRouteAssist.LimitAdvance` は、直進できない交差点を 1 フレームで通り越さないよう、進む距離を交差点までに抑えます。

## 抜粋の範囲

シーン、プレハブ、設定アセット、音声、画面表示、センサー通信、チュートリアルの進行、給水処理の本体は含めていません。主な依存先は `AtomUdpBridge`（センサー通信）、`CupDisturbanceSystem`（傾きの発生）、`GameStateManager`（進行の管理）、`GameBalance`（調整値）、`WaterSystem`（水量）、`HomeAutoRefill`（給水）です。

## その他の公開コード

上記12件以外は、以前に公開した参考実装です。提出版の内容と異なる場合があります。

- [デバイス側のプログラム](Firmware/CupDeviceController/CupDeviceController.ino)　ATOM Matrix、hapStak、M5Unified、Adafruit NeoPixel を使用。Wi-Fiの設定と送信先IPアドレスは例示用の値です。
- [ステージ・メニュー・演出](Assets/Game)　／　[練習ステージ](Assets/CupPracticeStage)　／　[ゴール演出](Assets/CupGoalDelivery)
- [シーンの構築](Assets/Scripts/Editor/Scenes)　／　[UI・音声の設定](Assets/Scripts/Editor/Setup)　／　[動作確認用のコード](Assets/Scripts/Diagnostics)
