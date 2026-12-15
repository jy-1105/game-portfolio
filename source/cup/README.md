# こぼさない一歩

[作品紹介](https://jy-1105.github.io/game-portfolio/#cup-tech)　／　[プレイ動画](https://jy-1105.github.io/game-portfolio/media/cup.mp4?v=20261215d)　／　[作品説明書（PDF）](../../docs/cup.pdf)

実物のカップを傾けて揺れを抑え、水を残したまま目的地を目指す体感型ゲームです。

卒業研究「カップ型デバイスを用いた手の震えを伴う水運びゲームの制作」として、2026年6月から個人で開発しています。企画、カップ型デバイスの製作、ゲーム全般を担当しました。室内の3Dモデルと水のシェーダーには既存素材を利用しています。

## 操作の流れ

カップの加速度と角速度を約20ミリ秒ごとにWi-Fi経由で送り、Unityで持ち方を補正します。画面上で起きた揺れと水の流出は、振動に変えてカップへ返します。

方向転換後に立て直す猶予を設けています。説明書の成否判定の保留に加え、現在はチャレンジ中に曲がった直後の流出量も調整しています。最新のコードの初期値は、判定保留が0.5秒間、流出量は1.2秒間だけ通常の30％です。

## 主な実装

[代表コード（8件・ZIP）](https://jy-1105.github.io/game-portfolio/downloads/Kobosanai-Ippo-SelectedSource.zip)　／　[公開コード一式（187件・ZIP）](https://jy-1105.github.io/game-portfolio/downloads/Kobosanai-Ippo-AllSource.zip)

| 説明書 | ソースコード | 見どころ |
| --- | --- | --- |
| 4ページ | [CupGripCalibration.cs](Assets/Scripts/Device/CupGripCalibration.cs#L28) | 握ったときの姿勢と前傾から、操作の基準軸を計算 |
| 5ページ | [ImuCalibration.cs](Assets/Scripts/Device/ImuCalibration.cs#L207) | 微小な入力を抑えて傾きを滑らかに補間 |
| 3ページ | [CupCorrectionJudge.cs](Assets/Scripts/Gameplay/Cup/CupCorrectionJudge.cs#L143) | 水の減少と立て直しの成否を別々に判定 |
| 6ページ | [HapticFeedbackController.cs](Assets/Scripts/Device/HapticFeedbackController.cs#L245) | 手の震えと水の流出を別々の振動に変換 |
| 7ページ | [AtomUdpBridge.cs](Assets/Scripts/Device/AtomUdpBridge.cs#L134) | センサー値の受信と振動指示の送信 |
| 7ページ | [CupDeviceController.ino](Firmware/CupDeviceController/CupDeviceController.ino#L302) | デバイス側で二つの振動を上限内に合成 |
| 9ページ | [GameResultPresenter.cs](Assets/Scripts/UI/GameResultPresenter.cs#L163) | 水の残量と立て直しの成功回数からランクを決定 |
| 10ページ | [CupShakeSubmitPanel.cs](Assets/Scripts/UI/CupShakeSubmitPanel.cs#L143) | カップを振ったときに選択中のボタンを確定 |

チャレンジに3回以上成功すると、残水量で決まる基本ランクが1段階上がります。基本ランクがSの場合はS+になります。

リザルトの「残った水」はゴール時の残量、「こぼした水」はプレイ中にこぼした水の累計です。給水器で補充できるため、合計は100%を超えることがあります。

## 収録範囲

C# 176件、シェーダー10件、カップのファームウェア1件の計187ファイルを公開しています。ゲームの動作に関わる主な処理は上の表から確認できます。

- [ゲームの主要な処理](Assets/Scripts)　／　[ステージ・メニュー・演出](Assets/Game)　／　[練習ステージ](Assets/CupPracticeStage)　／　[ゴール演出](Assets/CupGoalDelivery)
- [デバイス側のプログラム](Firmware/CupDeviceController/CupDeviceController.ino)　ATOM Matrix、hapStak、M5Unified、Adafruit NeoPixel を使用。Wi-Fiの設定と送信先IPアドレスは例示用の値です。

### 開発用ツールと動作確認

シーンやUIを組み立てるエディター拡張と、動作を確認するためのコードも収録しています。

- [シーンの構築](Assets/Scripts/Editor/Scenes)　／　[UI・音声の設定](Assets/Scripts/Editor/Setup)
- [動作確認用のコード](Assets/Scripts/Diagnostics)　／　[センサー入力の検証](Assets/Editor/CupGripCalibrationChecks.cs)

## 開発環境

Unity 2022.3、C#、Arduino（C/C++）を使用しています。外部パッケージや配布素材のコード、シーン、モデル、設定、メタデータなどは含みません。コード閲覧用で、このフォルダだけではゲームを起動できません。
