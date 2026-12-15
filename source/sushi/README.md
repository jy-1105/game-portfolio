# VR寿司弾丸

[作品紹介](https://jy-1105.github.io/game-portfolio/#sushi-tech)　／　[プレイ動画](https://jy-1105.github.io/game-portfolio/media/sushi.mp4)　／　[作品説明書（PDF）](../../docs/sushi.pdf)

注文どおりに握った寿司をお客さんに投げて届けるVR接客アクションです。

2025年12月、プログラマー2名とグラフィック・資料収集担当1名の3名で、約1か月かけて制作しました。

## 担当範囲

- **沈 周用**　注文アイコンを頭上に出す仕組みを提案・実装。客の着席、注文・正誤判定、クレーマー対応を担当しました。ゲーム全体の制限時間（90秒）と注文ごとの制限時間を管理するタイマーは、どちらも私が実装しました。注文とクレーマーの処理にはメンバーが一部機能を追加しました。
- **チームメンバー**　寿司を握って投げる操作、チュートリアル、録画処理の初期実装などを担当しました。
- **完成後の個人改修（2026年9〜10月）**　注文の状態管理、投げる処理の共通化、リザルトへのデータ受け渡し、リプレイ画像の縮小と保存枠の再利用などを担当しました。

非VRの開発ビルドで、録画1回あたりのメインスレッド平均停止時間が4.60 msから0.03 msに、リプレイ画像のメモリ使用量が791 MBから24.7 MBに減少しました。停止時間は1回の実行で録画30回の平均を求め、改修前後を交互に各3回実行して中央値を比較しました。

[ゲーム全体のタイマー](Assets/Scripts/Managers/GameTimer.cs#L15)　／　[注文ごとのタイマー](Assets/Scripts/Customer/CustomerOrderWithTimer.cs#L101)

## 主な実装

[代表コード（7件・ZIP）](https://jy-1105.github.io/game-portfolio/downloads/VR-Sushi-Dangan-SelectedSource.zip)　／　[公開コード一式（40件・ZIP）](https://jy-1105.github.io/game-portfolio/downloads/VR-Sushi-Dangan-AllSource.zip)

| 説明書 | ソースコード | 見どころ |
| --- | --- | --- |
| 3ページ | [HeadUIFollower.cs](Assets/Scripts/Customer/HeadUIFollower.cs#L41) | 注文パネルをお客さんの頭に追従させ、カメラに向ける |
| 5ページ | [CustomerOrderView.cs](Assets/Scripts/Customer/CustomerOrderView.cs#L31) | 注文アイコンを表示し、残り時間に応じてゲージの色を変更 |
| 5ページ | [CustomerOrderWithTimer.cs](Assets/Scripts/Customer/CustomerOrderWithTimer.cs#L122) | 注文と届いた寿司を照合し、誤配なら注文を維持 |
| 4ページ | [CustomerSitting.cs](Assets/Scripts/Customer/CustomerSitting.cs#L68) | 座席までの経路を確認し、着席を注文側に通知 |
| 6ページ | [AngryCustomer.cs](Assets/Scripts/Customer/AngryCustomer.cs#L114) | わさびが続けて当たっても撃退処理は一度だけ実行 |
| 8ページ | [ReplayRecorder.cs](Assets/Scripts/Managers/ReplayRecorder.cs#L43) | GPU上で画像を縮小し、保存枠を再利用 |
| 7ページ | [PlayResult.cs](Assets/Scripts/Managers/PlayResult.cs#L39) | スコアと録画画像をリザルト画面に引き継ぐ |

## 収録範囲

チームで制作した[スクリプト全40件](Assets/Scripts)を公開しています。客の処理8件、ゲームプレイ12件、管理処理14件、テスト6件です。

Unity 2022.3、C#、SteamVR Plugin（Interaction System）を使用しています。シーン、プレハブ、SteamVRのパッケージ、メタデータなどは含みません。コード閲覧用で、このフォルダだけではゲームを起動できません。
