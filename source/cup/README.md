# こぼさない一歩 ｜ 主要ソースコード

[作品紹介](https://jy-1105.github.io/game-portfolio/#cup-tech)　／　[作品説明書（全7ページ）](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df)　／　[主要ソースをダウンロード（C# 12ファイル・ZIP）](https://jy-1105.github.io/game-portfolio/docs/Kobosanai-Ippo-SelectedSource.zip?v=b677c11f)

振動するカップ型デバイスを傾け、画面のカップを立て直しながら水を運ぶゲームです。キーボードのみでも操作可能です。

2026年6月～12月に卒業研究として個人で制作し、企画、ゲームの実装、デバイスの製作、マイコンの制御を担当しました。

- **開発環境**　Unity 2022.3.30f1（C#）、Arduino（C/C++）
- **既存素材**　室内の3Dモデル（Brick Project Studio）、水のシェーダー（Liquid Shader）
- **生成AIの利用**　改善案の検討、コードの作成・修正・検証の補助、資料作成

BGMの事前読み込みで、自宅ステージの操作開始前後の最大フレーム時間を **92.4 ms から 8.2 ms** に短縮しました。Windows開発ビルドの模擬入力で、操作開始の0.1秒前から0.5秒後までを各3回測定し、中央値を比較しました。

## キーボードで遊ぶには

別途配布のWindows版を展開し、`Kobosanai-Ippo.exe` を起動します。  
「スタート」→「チュートリアル」→「持ち方の調整」→「キーボード操作」を選びます。

方向キーでカップの傾きを調整します。Aキーで左折、Dキーで右折、Escキーで一時停止します。

## 作品説明書とコードの対応

| 作品説明書 | 実装 | コード |
| --- | --- | --- |
| [4ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df#page=4) | 持ち方に合わせて前後・左右の軸を求める | [CupGripCalibration.cs](Assets/Scripts/Device/CupGripCalibration.cs#L46-L49) |
| [5ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df#page=5) | 手の震えと水の流れを表す振動を合成する | [CupDeviceController.ino](Firmware/CupDeviceController/CupDeviceController.ino#L328-L342)（参考・ZIP対象外） |
| [6ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df#page=6) | 反対のキーで勢いを抑え、水平に近い範囲で操作した時間を判定する | [SteerBalance.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs#L102-L151) |
| [7ページ](https://jy-1105.github.io/game-portfolio/docs/cup.pdf?v=c82092df#page=7) | プレイ用とクリア用のBGMを事前に読み込む | [BackgroundMusicController.cs](Assets/Scripts/Audio/BackgroundMusicController.cs#L79-L80) |

## 公開コードの範囲

公開用ZIPには、ゲーム本編から抜粋したC# 12ファイルとREADMEを収録しています。コード閲覧用のため、ZIP単体ではビルドできません。デバイス用のファームウェアは別途公開しています。

## 1. 持ち方に合わせた入力補正

センサーの向きは、カップの持ち方によって変わります。センサーの軸をそのまま使うと、前に傾けたつもりでも横に傾くことがあります。プレイ前に「水平に持つ」「画面に向けて傾ける」「水平に戻す」の順に持ち方を調整します。

実物のカップを5通りの持ち方でそれぞれ5方向に傾け、全25通りで画面の判定方向が実際に傾けた方向と一致することを確認しました。実機で確認したのは方向のみです。説明書4ページの20°は模擬入力の設定値です。

- **基準軸の計算** — `TryCreate` は、水平に持ったときの加速度の向きを「上」とします。内積を使って前傾時の加速度から鉛直成分を除き、外積で「右」と「前」を求めます。傾きが小さすぎて前の向きが決まらない場合や、大きすぎる場合は失敗を返します。
- **傾きの計算** — `MeasureTilt` は、加速度をこの三つの軸に投影し、前後と左右の傾き（度）を返します。
- **サンプルの選別** — `CupGripCalibration.Feed` は、古いデータ、重複したデータ、カップを動かしている間のデータを基準に使いません。

[ImuCalibration.cs](Assets/Scripts/Device/ImuCalibration.cs) は、この結果をプレイ中のカップの傾きに反映します。

## 2. BGM の事前読み込み

ステージの初期化時に、プレイ用とクリア用のBGMに対して`LoadAudioData()`を呼び出し、両方のAudioClipで「Load In Background」を有効にしています。これにより、最初の再生時に集中していた読み込みの負荷を抑えています。

読み込みの要求は `Awake` で一度だけ行い、曲の切り替えとフェードは `Update` で行います。「Load In Background」は音声ファイルのインポート設定なので、本資料のコードには現れません。

## 3. 方向キーで水平を保つ操作

左右の傾きには←・→、前後の傾きには↑・↓を使います。Windows版では、方向キーを切り替え、水平から11°以内で操作した時間が合計0.5秒に達すると成功です。

- [SteerBalance.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalance.cs) — `Move` は、押した向きへカップを動かし続けます。キーを離しても、直前の向きへゆっくり傾き続けます。`Judge` は、水平に近い範囲でキーを操作している時間を合計します。範囲を外れても、短い猶予の間はたまった時間を減らしません。
- [SteerBalanceSettings.cs](Assets/Scripts/Gameplay/Cup/Keyboard/SteerBalanceSettings.cs) — チュートリアル・家・病院で同じ設定アセットを使います。判定時間（`balanceSeconds`）の初期値は1秒で、Windows版では設定アセットで0.5秒に調整しています。
- [CupCorrectionJudge.cs](Assets/Scripts/Gameplay/Cup/CupCorrectionJudge.cs) — `StartKeyboardBalance` で開始し、`Evaluate` で成功と時間切れを決めます。設定アセットがない場合に使う以前の操作の分岐も残っていますが、現在の三つのステージでは使用していません。
- [CupInputMode.cs](Assets/Scripts/Device/CupInputMode.cs)、[ImuInputSelector.cs](Assets/Scripts/Device/ImuInputSelector.cs)、[MockImuInputProvider.cs](Assets/Scripts/Device/MockImuInputProvider.cs) — 専用デバイスとキーボードの切り替えと、方向キーの読み取りを行います。

## 4. 給水器の手前で押した旋回キーの予約

「家」のキーボード操作では、給水器のすぐ先に部屋の出口があります。出口へ曲がるキーを早めに押しても給水を逃さないよう、入力を一つだけ覚えておき、給水の後に一度だけ曲がります。

1. [AutoRunner90TurnController.cs](Assets/Scripts/Gameplay/Player/AutoRunner90TurnController.cs) の `CheckTurnInput` が A・D キーを読みます。
2. [ChoiceRouteAssist.cs](Assets/Scripts/Stages/Home/ChoiceRouteAssist.cs) の `RequestTurn` が曲がれる交差点を探し、曲がる直前に `turnGate` を呼びます。
3. [CorridorChoicesGameBridge.cs](Assets/Scripts/CorridorChoicesGameBridge.cs) の `CanReserve` が、給水で止まる地点が出口より手前にあるかを調べ、`Reserve` が向きを記録します。給水後、`UpdateReservedTurn` が旋回を一度だけ実行します。

また、`ChoiceRouteAssist.LimitAdvance` は、直進できない交差点を 1 フレームで通り越さないよう、進む距離を交差点までに抑えます。

## 抜粋の範囲

シーン、プレハブ、設定アセット、音声、画面表示、センサー通信、チュートリアルの進行、給水処理の本体は含めていません。主な依存先は `AtomUdpBridge`（センサー通信）、`CupDisturbanceSystem`（傾きの発生）、`GameStateManager`（進行の管理）、`GameBalance`（調整値）、`WaterSystem`（水量）、`HomeAutoRefill`（給水）です。

## デバイス側のコード（公開用ZIPの対象外）

[CupDeviceController.ino](Firmware/CupDeviceController/CupDeviceController.ino) の `applyLayerMix` では、手の震えと水の流れを表す振動を合成し、強さが上限を超えるときは両方を同じ割合で弱めます。

ATOM Matrix、hapStak、M5Unified、Adafruit NeoPixelを使用しています。Wi-Fiの接続情報と送信先IPアドレスは例示用の値です。
