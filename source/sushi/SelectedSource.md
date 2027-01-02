# VR寿司弾丸　選抜ソースコード

東海大学　沈 周用　／　作品説明書 v3.2 対応

本資料はコード閲覧用の抜粋であり、単体ではビルドできません。
収録した C# 18ファイルは、提出用の実行ファイルのビルドに使ったソースと同一です。

## 最初に読むコード

1. [HighlightSelector.cs](Assets/_Project/Scripts/Managers/HighlightSelector.cs)　`Overlaps` / `CanAdd` / `ConfirmPending`
   残す場面を優先度と時刻の重なりで決め、直後の画像を1枚保存できてから元の場面と入れ替えます。
2. [ReplayRingBuffer.cs](Assets/_Project/Scripts/Managers/ReplayRingBuffer.cs)
   直近3秒分の画像を循環させ、成功時に古い順に読み出します。
3. [SushiThrowable.cs](Assets/_Project/Scripts/Gameplay/SushiThrowable.cs)　`TryDeliverTo`
   寿司1貫につき提供判定を一度だけ確定し、受付外なら確定せずに残します。

## 担当範囲

3名（プログラマー2名）のチーム制作です。**録画機能の原型と、寿司を握って投げる操作は、他のメンバーが実装しました。**

- 制作時の担当：頭上に注文を表示するUIの提案・実装、着席処理・提供判定・タイマー
- 完成後の個人改修（2026年9月〜2027年1月、再検証を含む）：ハイライトの仕様設計と重複判定の実装、画像管理の改善、ハイスコア判定の修正

他のメンバーが実装した録画機能に、成功場面を最大3つ選び、発生順に再生する仕組みを加えました。
選出時は録画済みの画像を共有し、画像のコピーを省きました。

共同で作ったファイルも含まれます。次の表の「担当区間」以外は、他のメンバーの実装を含みます。

## 収録ファイル

### ① 注文表示と提供判定（作品説明書 2〜5ページ）

| ファイル | 説明書 | 役割 | 担当区間 |
|---|---|---|---|
| [HeadUIFollower.cs](Assets/_Project/Scripts/Customer/HeadUIFollower.cs) | P4 | `LateUpdate` で注文パネルを客の頭上に保つ | 全体 |
| [CustomerOrderView.cs](Assets/_Project/Scripts/Customer/CustomerOrderView.cs) | P4 | 注文アイコンと残り時間の表示 | 全体 |
| [CustomerOrderWithTimer.cs](Assets/_Project/Scripts/Customer/CustomerOrderWithTimer.cs) | P4・5 | 注文の開始、`ReceiveSushi` での照合、時間切れ | 全体の設計と実装（制作中に他のメンバーの変更も含む） |
| [CustomerSitting.cs](Assets/_Project/Scripts/Customer/CustomerSitting.cs) | P4 | 席への移動と着席の通知 | 全体の設計と実装（同上） |
| [SushiThrowable.cs](Assets/_Project/Scripts/Gameplay/SushiThrowable.cs) | P5 | 投げた寿司と客の接触 | `TryDeliverTo` の提供判定。握る・投げる操作は他のメンバーの実装が原型 |
| [ScoreManager.cs](Assets/_Project/Scripts/Managers/ScoreManager.cs) | P3 | 得点の集計とハイスコア | `SettleUntil`・`RegisterCorrectAt` の減点反映の順序とハイスコア判定。原型は他のメンバーの実装 |
| [GameTimer.cs](Assets/_Project/Scripts/Managers/GameTimer.cs) | P2・3 | 90秒の計時と結果の引き渡し | 全体の設計と実装（同上） |
| [SushiKind.cs](Assets/_Project/Scripts/Gameplay/SushiKind.cs)・[SushiOrderData.cs](Assets/_Project/Scripts/Gameplay/SushiOrderData.cs) | P4 | 寿司の種類と注文データの型 | 参照用 |

### ② 記録とハイライトの選定（6ページ）

| ファイル | 役割 | 担当区間 |
|---|---|---|
| [ReplayRecorder.cs](Assets/_Project/Scripts/Managers/ReplayRecorder.cs) | 0.2秒ごとの縮小記録と、成功の通知の受け付け | 録画の原型は他のメンバー。GPU上での記録、ハイライトの記録範囲、画像の寿命管理を改修 |
| [HighlightDetector.cs](Assets/_Project/Scripts/Managers/HighlightDetector.cs) | 提供・撃退の成功を場面の種類に分類 | 完成後に追加 |
| [HighlightEvent.cs](Assets/_Project/Scripts/Managers/HighlightEvent.cs) | 場面の種類（値が優先度）と発生時刻 | 完成後に追加 |
| [HighlightSelector.cs](Assets/_Project/Scripts/Managers/HighlightSelector.cs) | 最大3場面の選定と入れ替え | 完成後に追加。重複判定の `Overlaps` は自分で書き直しました |
| [ReplayRingBuffer.cs](Assets/_Project/Scripts/Managers/ReplayRingBuffer.cs) | 直近3秒（15枚）の保持 | 完成後に追加 |

### ③ 画像の所有権と結果画面（3・7ページ）

| ファイル | 役割 | 担当区間 |
|---|---|---|
| [HighlightClip.cs](Assets/_Project/Scripts/Managers/HighlightClip.cs) | 1場面分の画像と参照の管理 | 完成後に追加 |
| [ReplayFramePool.cs](Assets/_Project/Scripts/Managers/ReplayFramePool.cs) | 参照数が0の画像だけを再利用 | 完成後に追加 |
| [PlayResult.cs](Assets/_Project/Scripts/Managers/PlayResult.cs) | 成績とハイライトを結果画面へ引き渡し、解放 | 完成後に追加 |
| [ResultManager.cs](Assets/_Project/Scripts/Managers/ResultManager.cs) | 結果の表示とハイライトの再生 | `PlayReplay`・`ShowReplayFrame`・`ClearResult`。結果画面の原型は他のメンバーの実装 |

## 収録していないもの

寿司を握る処理、クレーマー、メニュー、シーン、素材、SteamVR Plugin、検証ツールは収録していません。
そのため、`GameFx`・`RankData`・`SeatPoint`・`SushiType`・`TitleManager`・`IPageNavigator` などの参照先は、本資料だけでは確認できません。

## ハイライトの仕様と生成AIの利用

狙いを定めて投げる動作も見返せるように、成功前3秒と成功後2秒を記録します。場面が重なる場合は優先度の高い方を残し、最大3場面を発生順に再生します。

ハイライトの記録範囲と選定条件は自分で決めました。実装には生成AIを活用し、場面の重複判定（`HighlightSelector.Overlaps`）は自分で書き直しました。

同じ優先度のテストデータを使い、成功時刻の差が5秒未満なら後の場面だけが、ちょうど5秒なら両方が残ることを確認しました。

ChatGPTで要件を整理し、Claude CodeとUnity MCPを使ってコードとテストを生成しました。自動検証と処理時間の計測は非VR環境で行いました。資料作成にも生成AIを利用しました。

ゲーム内の効果音・音声にはVeoを使用しました。

ゲーム内の3Dモデル　寿司は [GASTRO: Sushi Food Pack FREE](https://assetstore.unity.com/packages/3d/props/food/gastro-sushi-food-pack-free-by-yaro-team-266512) を、客などの人物には [Mixamo](https://www.mixamo.com/) のモデルを使用しました。その他のモデルはチームで制作しました。素材はこのZIPに含まれていません。
