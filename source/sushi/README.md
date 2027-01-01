# VR寿司弾丸 ｜ 主要ソースコード

[作品紹介](https://jy-1105.github.io/game-portfolio/#sushi-tech)　／　[プレイ動画（57秒）](https://jy-1105.github.io/game-portfolio/media/sushi.mp4)　／　[作品説明書（v3.2・全7ページ）](https://jy-1105.github.io/game-portfolio/docs/sushi.pdf?v=decf5b8a)　／　[C# 9件のZIP](https://jy-1105.github.io/game-portfolio/docs/VR-Sushi-Dangan-SelectedSource.zip)　／　[Windows x64版](https://github.com/jy-1105/game-portfolio/releases/download/sushi-windows-2026-12-30/VR-Sushi-Dangan-Windows-x64.zip)

客の頭上に表示された注文を見て、握った寿司をカウンター越しに投げて届けるVRゲームです。制限時間は90秒です。

2025年12月、プログラマー2名とグラフィック・資料収集担当1名の計3名で、約1か月かけて制作しました。

## 担当範囲

- **沈 周用**　注文アイコンを客の頭上に表示する仕組みを提案・実装。客の着席、注文受付、配膳判定、クレーマー対応、ゲーム全体と注文ごとのタイマーを担当しました。
- **チームメンバー**　寿司を握って投げる操作、チュートリアル、録画機能の初期実装を担当。注文とクレーマーの処理にも一部機能を追加しました。
- **完成後の個人改修**　注文の状態管理、加点と減点の処理順、リプレイ画像の縮小と保存枠の再利用、結果画面へのデータの引き継ぎを見直しました。実装と検証の補助に生成AIを利用しました。

## 作品説明書とコードの対応

作品説明書 v3.2 の6・7ページでは、ハイライト機能を追加した後の仕組みを紹介しています。公開中のコードとWindows版、以下の測定結果は追加前のものです。

下記の9件が公開用ZIPのC#ファイルと一致します。ほかのファイルは以前の公開版の参考資料です。

| 作品説明書（旧版 v2.1） | 実装 | コード |
| --- | --- | --- |
| 3ページ | ゲーム終了時に得点を確定 | [GameTimer.cs](Assets/Scripts/Managers/GameTimer.cs#L65-L87) |
| 3ページ | 結果画面への引き継ぎと画像の解放 | [PlayResult.cs](Assets/Scripts/Managers/PlayResult.cs#L39-L53) |
| 4ページ | 客の頭に追従してパネルをカメラに向ける | [HeadUIFollower.cs](Assets/Scripts/Customer/HeadUIFollower.cs#L37-L47) |
| 4ページ | 注文アイコンと残り時間を表示 | [CustomerOrderView.cs](Assets/Scripts/Customer/CustomerOrderView.cs#L31) |
| 5ページ | 同じ寿司による二重加点・減点を防止 | [SushiThrowable.cs](Assets/Scripts/Gameplay/SushiThrowable.cs#L175-L182) |
| 5ページ | 誤配後も元の注文と期限を維持 | [CustomerOrderWithTimer.cs](Assets/Scripts/Customer/CustomerOrderWithTimer.cs#L128) |
| 5ページ・補足 | 配膳時刻までの減点を反映してから加点 | [ScoreManager.cs](Assets/Scripts/Managers/ScoreManager.cs#L89-L98) |
| 6・7ページ | GPU上で縮小し、50枚の保存枠を再利用 | [ReplayRecorder.cs](Assets/Scripts/Managers/ReplayRecorder.cs#L44-L90) |
| 6ページ | 直近約25秒分を撮影順に再生 | [ResultManager.cs](Assets/Scripts/Managers/ResultManager.cs#L251) |

## リプレイの記録と再生

0.5秒ごとに画面を記録します。51枚目からは[最も古い保存枠を再利用](Assets/Scripts/Managers/ReplayRecorder.cs#L70-L90)し、終了時に[撮影順に並べ直して](Assets/Scripts/Managers/ReplayRecorder.cs#L95-L114)結果画面に渡します。

<a id="measurement"></a>

## 測定条件と結果

| 測定対象 | 改修前 | 改修後 |
| --- | ---: | ---: |
| 1枚記録する際のメインスレッドの呼び出し時間 | 6.15 ms | 0.04 ms |
| 保存画像50枚のメモリ使用量（Unity計測） | 791.0 MB | 24.7 MB |
| 保存解像度 | 1920×1080 | 480×270 |
| 保存方法 | CPUから読み取り可能なTexture2D | GPU上のRenderTexture |

改修前の処理をUnity Profilerで15回調べたところ、呼び出し時間の約84％を画像の読み戻し待ちが占めていました。読み戻しの省略に加え、保存解像度と保存枠の管理方法も変更しています。

- **条件**　Unity 2022.3.30f1、Windows 11 x64 開発ビルド、Direct3D 11、Ryzen 5 5600X、RTX 3060 Ti。非VR・1920×1080・固定カメラ・入力なし・VSyncオフ・FPS上限なし。
- **集計**　各方式を90秒ずつ3回測定。初回の記録と待ち時間を含む各回の平均呼び出し時間から中央値を求めました。改修前は計536回、改修後は計537回記録しました。
- **測定範囲**　GPUの処理時間とHMDでのフレームレートは未測定です。90 fpsに制限した参考測定では、録画時のフレーム間隔の中央値はどちらも11.11 msでした。

## 起動環境

Windows x64、SteamVR（OpenVR）、対応HMDとコントローラー2台が必要です。SteamVRを起動し、ZIPをすべて展開して `New Sushi Master.exe` を実行してください。この版のHMDでの動作は未確認です。

ソースは閲覧用です。Unityのシーン、プレハブ、外部パッケージ、設定を含まないため、このフォルダーだけではビルドできません。
