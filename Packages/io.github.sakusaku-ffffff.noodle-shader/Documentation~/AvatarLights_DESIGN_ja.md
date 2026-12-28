# アバター内蔵ライト 設計書（Issue #38）

状態: v4（実機確認後の修正を反映。付録 A・B・C）

前提環境: Unity 2022.3 / VRChat SDK 3.7.1〜3.10.4 / Modular Avatar（VRChat SDK 3.7 以降は Unity 2022.3 が必須）。C# は互換性のため古めの構文に留める

## 1. 目的と非目標

アバターに最大 3 個のライトを任意で内蔵し、ワールドの照明に依存せず好きな位置・向きからアバターを照らせるようにする。
VRChat アバター（PC / Built-in RP）向けの **Editor 拡張**。ランタイムスクリプトは使わない（アバターでは Udon も C# も動かないため、
VRChat Constraints・Animator・Expressions Menu・Modular Avatar だけで実現する）。

非目標:
- Android / Quest 対応（ライトとカスタムシェーダーは PC 専用。既存の掴めるライトと同じ扱い）
- ライトの影・クッキー・スポットライト（影オプションは作らない）
- 既存「掴めるライト」（`Editor/NoodleAvatarSetup.cs`）の置き換え。別機能として共存させる（パラメーター名・階層名・生成アセットを分ける）

## 2. 要件と実現方式の対応

| 要件 | 実現方式 |
|---|---|
| ライトは任意 | 生成ウィンドウで「作成 / 削除」。ライト数 1〜3 を指定。生成物は `BP_AvatarLights` 1 つに集約し、オブジェクトの削除は 1 回の操作（Undo 可）。生成したコントローラーは残り、再生成で上書きする |
| 複数ライト同時 | `Light1`〜`Light3` を独立した階層・パラメーター・アニメーターレイヤーで持つ |
| 位置がボーンに付く / World Fix | 各ライトの根に `VRCPositionConstraint`（ソース = 候補ボーン、選んだボーンのウェイトだけ 1）を付ける。`FreezeToWorld` を Animator で ON/OFF して位置・回転・照射方向を固定する（§2 末尾の期待動作） |
| Point / Directional 切替 | `Light.type` はアニメーションできないので、**Point 用と Directional 用の GameObject を別に持ち** `m_IsActive` で切り替える。ライトごとに「切替可 / Point のみ / Directional のみ」を選べ、片方だけなら Light は 1 つしか作らない |
| 向きは常に指定 Bone に追従 | ライトの親に `VRCAimConstraint`（+Z を Bone へ向ける）。ソースは候補ボーンを並べ、**ウェイトを Animator で one-hot 切替** |
| Bone を EX Menu から選択 | Int パラメーター `Bone`（メニュー用）+ トグル（Value = ボーン番号）。位置と向きの Constraint のウェイトを同じクリップで one-hot 切替。同期するときは番号を 1〜3 本の Bool に詰めて送る（§5） |
| 強度・色 | Float パラメーター + Motion Time（既存グラブライトと同じ方式） |
| 位置を 3 次元で自由に | 軸ごとに入れ子の Transform を 3 つ持ち、それぞれの `localPosition` を 1D ブレンドツリーで駆動。操作はラジアル 3 本（X / Y / Z） |

**期待動作（Issue #38 本文の補足は初期案のまま。ここを正とする）**
- 通常: ライトは「選んだボーンの位置 + ずれ」に付いて動き、向き（Directional の照射方向）は選んだボーンの方を向き続ける。
  Point は向きが見た目に影響しないが、位置はボーンに付く
- ワールド固定オン: **位置・回転・照射方向をすべて、固定した瞬間のまま止める**。固定中にボーンが動いても照射方向は変わらない
  （位置は `VRCPositionConstraint`、回転は `VRCRotationConstraint`、照射方向は `VRCAimConstraint` の `FreezeToWorld`）
- ワールド固定オフ: 位置・向きの追従が再開する。固定中にボーンを切り替えた場合は、解除時に新しいボーンへ追従する

解釈:
- Directional の「方向」= **ライト位置 → 指定 Bone のベクトル**（Aim の +Z が Bone を向く）。World Fix で位置を固定しても、Bone が動けば向きは追従する。
  「Bone の回転方向に照らす」という別解釈もありうるが、Issue 補足の「位置そのものではなく、指定 Bone への方向の変化」に合わせてこちらを採る
- Point は向きが結果に影響しないが、Aim は常にかけたままにする（実害なし。Aim 自体が Bone の真上・真下でロールを失っても影も cookie も無いので見た目に影響しない）
- 狙う点は Bone の原点（頭なら首の付け根付近で顔の中心より低い）。ターゲットのオフセットは将来課題

## 3. ファイル構成

```
Editor/NoodleAvatarLights.cs      新規。EditorWindow + 生成ロジック
Editor/AvatarToolUtil.cs               新規。Avatar 系 Editor ツール共通のヘルパー（internal static）
Editor/NoodleAvatarSetup.cs       既存。重複ヘルパーを AvatarToolUtil に置き換える（挙動変更なし。独立コミット）
Documentation~/AvatarLights_DESIGN_ja.md  本書
各 .meta                                Unity 用
生成物: Assets/NoodleShader/AvatarLights/Generated/AvatarLights_{アバター名}.controller
```

- メニュー: `Tools/Noodle Shader/アバター内蔵ライト`（既存ウィンドウは肥大化させない）
- 名前空間 `NoodleShader.EditorTools`、asmdef なし。VRC SDK / Modular Avatar の型はリフレクションと `SerializedObject` で扱う
- `AvatarToolUtil` に移すもの: `FindType` / `EnsureFolder` / `Prop` / `SetInt|Float|Bool|String|Obj|Curve` / `NewChild` / `NewClip` / `LinearCurve` / `AddLayer` / `AddState` / `AddTransition`（既存シグネチャのまま）、
  色グラデーション定数、VRChat のレイヤー番号定数。既存ファイルは `using static` で呼び、**移した旧メソッドは必ず削除する**（残すとクラス内メンバーが優先され二重定義になる）
- 新規ヘルパー: Int 条件・複数条件・Any State 遷移用の `AddConditionalTransition` / `AddAnyTransition`、複数のサブパラメーターと同期・保存フラグを取れる `AddMenuControl`（既存の `AddMenuItem` はシグネチャを保つ）
- 生成コントローラーのファイル名にアバター名を入れる（複数アバターのシーンで他方を壊さないため）

## 4. 生成される階層

```
BP_AvatarLights                    アバター直下・identity。MA Merge Animator / MA Parameters
├─ Follow                          空。回転の追従元（identity）。ワールド固定で回転も止めるために使う
├─ Light1                          VRCPositionConstraint（ソース = 候補ボーン、全軸 Freeze 対象）
│                                  + VRCRotationConstraint（ソース = Follow。ワールド固定を使うときだけ）
│   └─ OffX                        localPosition = (x, 0, 0)    ← PosX レイヤーが駆動（選んだボーンからのずれ。軸はアバター基準）
│       └─ OffY                    localPosition = (0, y, 0)    ← PosY
│           └─ OffZ                localPosition = (0, 0, z)    ← PosZ
│               └─ Aim             VRCAimConstraint（ソース = 候補ボーン × N）
│                   ├─ Point       Light（Point。自分の画面用）  ※種類が Point のみ / 切替可のとき
│                   ├─ PointRemote Light（Point。他の人の画面用。範囲を絞る） ※他の人にも見せるとき
│                   ├─ Directional Light（Directional）      ※種類が Directional のみ / 切替可のとき
│                   └─ Marker      小さな Unlit 球            ※目印オプション
├─ Light2 / Light3 …
└─ Menu                            MA Menu Installer + MA Menu Item（SubMenu「アバターライト」）
    └─ ライト1 / ライト2 / ライト3  (SubMenu)
        ├─ ライト         Toggle   {P}/On
        ├─ 平行光源       Toggle   {P}/Dir        （切替可のときのみ）
        ├─ ワールド固定   Toggle   {P}/Fix
        ├─ 明るさ         Radial   {P}/Intensity
        ├─ 色             Radial   {P}/Color
        ├─ 追従ボーン     SubMenu  各ボーン Toggle（{P}/Bone = k）
        ├─ 位置           SubMenu  X / Y / Z（Radial ×3）
        └─ 目印           Toggle   {P}/Marker
```

- 位置を 3 つの入れ子 Transform に分ける理由: Mecanim は Transform の位置を Vector3 単位で扱うため、軸ごとに別レイヤーで `.x` だけ書くと、後勝ちのレイヤーが他軸を既定値で上書きする恐れがある。
  各レイヤーが**自分専用の Transform の 3 成分すべてを書く**（他の 2 成分は 0）ことで干渉を避ける
- `{P}` = `BPLight/1` など。既存の `GrabLight/*` と衝突しない
- 1 ページ 8 項目までなので、ライトごとのサブメニューは最大 8 項目、ボーンのサブメニューは最大 8 項目に制限する
- 位置を Position Constraint にして、ボーンの回転でオフセットが振り回されないようにする（Parent だとボーンの回転に追従して軌道を描いてしまう）。`Light{n}` の回転は常にアバター基準のまま
- 向きの Aim Constraint のソースも同じ候補ボーンで、位置と同じクリップでウェイトを切り替える。ライトはボーンのまわりを周り、Directional は「ライト → ボーン」の向きに照らす
- 凍結前の光源位置は「選んだボーンの位置 + 初期位置 + 調整量」（アバターのスケールに従う）。
  凍結中は位置と回転が固定されるので、位置調整の軸も **凍結した瞬間のアバターの向き**のまま動く。UI と本書に明記する
- シーン上の初期状態は、既定の種類の Light だけをアクティブにし、強度・色・ウェイト・位置もすべて既定値に揃える（アニメーション無効時・初期化前のフレームでも整合する）

## 5. パラメーター

| 名前 | 型 | 既定 | ビット | 備考 |
|---|---|---|---|---|
| `{P}/On` | Bool | 設定 | 1 | |
| `{P}/Dir` | Bool | 設定 | 1 | 切替可のときのみ。false = Point |
| `{P}/Fix` | Bool | false | 1 | **既定を true にしない**（FreezeToWorld は false→true の瞬間のポーズを保持する仕様のため）。saved も false |
| `{P}/Intensity` | Float 0..1 | 設定 | 8 | |
| `{P}/Color` | Float 0..1 | 0（白） | 8 | グラデーション |
| `{P}/Bone` | Int 0..N-1 | 0 | 0（同期時）/ 8 | メニュー用。**既定ボーンを常に index 0 に並べる**（Toggle を外すと値が 0 に戻るため）。同期するときは同期しない（下の `BoneB*` で送る） |
| `{P}/BoneB0..B2` | Bool | false | 1〜3 | 同期するときだけ。ボーン番号をビットに詰めたもの（候補 2 個: 1 bit / 3〜4 個: 2 bit / 5〜8 個: 3 bit） |
| `{P}/PosX` `PosY` `PosZ` | Float 0..1 | 0.5 | 8×3 | ラジアルは 0..1。0.5 = 初期位置。2 軸パペットは VR でスティックが戻って値を保てないため採用しない |
| `{P}/Marker` | Bool | false | 1 | 目印オプション |

- 1 ライトあたり最大 47 bit、3 ライトで 141 bit（ボーンのビットパッキング前は 52 / 156 bit）。ウィンドウに合計を常に表示する（アバターの既存パラメーターとの合計 256 bit 上限は別途確認が必要と明記）
- 機能ごとにオン / オフできる（明るさ / 色 / 追従ボーン / 位置 / 目印 / ワールド固定）。オフの機能はパラメーター・レイヤー・メニューを作らず、既定値で固定する
- Directional だけのライトは他の人には光を出さないので、点灯・種類・明るさは同期しない（0 bit）。ただし目印は他の人にも見えるので、目印を使うときは目印の位置・見た目を決める位置・ボーン・固定・色は同期する（目印がなければこれらも同期しない）。
- 「他の人にも反映する（同期）」を 1 つ持つ。オフなら全パラメーターを `localOnly`（0 bit）にする。「他の人にライトを見せない」ときは同期を強制的にオフにする
- **ボーン番号のビットパッキング**: 同期するとき、メニューの Int `Bone` は同期せず、専用レイヤー `BoneEncode` が `VRCAvatarParameterDriver`（`localOnly`）で自分の画面だけ番号を `BoneB*` に書き込む。
  他の人の画面ではドライバーは動かず、受け取った `BoneB*` を Bone レイヤーが Any State の条件（各ビットの If / IfNot）で読み、ウェイトを切り替える。ドライバーの設定項目は生成前にチェックし、無ければ中断する
- MA Parameters の syncType: NotSynced=0 / Int=1 / Float=2 / Bool=3

## 6. アニメーター設計

1 ファイル `AvatarLights_{アバター名}.controller`。MA Merge Animator（Relative、Write Defaults は MA がアバターに合わせる）で FX に合流。
すべての状態は `writeDefaultValues = false` で作り、クリップは **対象プロパティをすべて明示する**。ベースレイヤーは `defaultWeight = 1` を明示する。

ライトごとのレイヤー（`BPLight{n} ...`）:

| レイヤー | 構成 |
|---|---|
| Switch | 状態 Off と「点灯状態」。種類が切替可なら Point / Directional の 2 状態（On と Dir の組み合わせで直接結ぶ。Any State 不使用）、片方だけなら On の 1 状態。クリップは `Point` / `Directional` の `m_IsActive`。常に既定状態 `Remote`（全消灯）を先頭に置き、組み込みの `IsLocal` が true（自分の画面）になったら Off へ遷移する。他の人の画面ではこの Light 群は常に消える |
| Remote | 「他の人にも見せる」ときだけ。`PointRemote` の `m_IsActive`。`!IsLocal` かつ On かつ（Dir でない）のときに点灯。Directional のライトは他の人には見えない |
| Intensity | Motion Time（`{P}/Intensity`）。クリップが存在する Light 全部の `m_Intensity`（Point と Directional で最大値別） |
| Color | Motion Time（`{P}/Color`）。存在する Light の `m_Color.r/g/b`、目印があればそのマテリアル色も同じクリップで |
| Bone | 候補ボーン N 個（N ≥ 2 のときのみ）。状態 k のクリップが、位置と向きの両方の Constraint の `Sources.source0..N-1.Weight` を全部書く（k のみ 1）。Any State → 状態 k（同期しないときは `Bone == k`、同期するときは `BoneB*` の全ビットが k と一致。自己遷移なし）。範囲外の値（候補を減らして作り直した後の保存値など）は 0 番へ戻す |
| BoneEncode | 同期するときだけ。状態 k（`Bone == k`）に入るたびに `VRCAvatarParameterDriver`（`localOnly`）が `BoneB*` へ k のビットを書く。他の人の画面では動かず、受け取った `BoneB*` を Bone レイヤーが読む |
| Fix | 状態 Follow / Frozen。クリップは `Light{n}` の `VRCPositionConstraint` と `VRCRotationConstraint`、`Aim` の `VRCAimConstraint` の `FreezeToWorld` のみ（位置だけ止めると、アバターが回ったときにオフセットが回ってしまうため回転も止める） |
| PosX / PosY / PosZ | 各 1 状態。1D ブレンドツリー（閾値 0・1）。両端クリップが対応する入れ子 Transform の `localPosition` の 3 成分を定数で書く（初期位置 ± 範囲 / 他 2 成分は 0） |
| Marker | 状態 Hide / Show。`Marker` の `m_IsActive` |

- 位置は「初期位置 ± 範囲」（既定: X/Z ±2 m、Y ±1.5 m）。初期位置・範囲は生成ウィンドウで指定
- レイヤー数はライト 1 個あたり最大 9。Direct ブレンドツリー（MA Merge Blend Tree など）でまとめる最適化は将来課題
- Bone / Fix 以外の VRC Constraint のプロパティはアニメーションしない（公式の注意: 参照の付け替えをアニメーションしない）

## 7. VRChat Constraint の設定方法

公式ドキュメントで確認済み: 名前空間 `VRC.SDK3.Dynamics.Constraint.Components`（`VRCPositionConstraint` / `VRCAimConstraint`）、
`FreezeToWorld` はアニメーション可能、凍結対象にしていない軸は固定されない（全軸を対象にする）、ソースのウェイトはアニメーション可能（先頭 16 ソースまで）。

未確認（実 SDK で要検証）: `SerializedObject` のプロパティパス。想定は `Sources.source{k}.SourceTransform` / `Sources.source{k}.Weight` / `Sources.totalLength` /
`FreezeToWorld` / `IsActive` / `Locked` / `SolveInLocalSpace` / `RebakeOffsetsWhenUnfrozen`、アニメーション属性名は `FreezeToWorld` と `Sources.source{k}.Weight`。

方針:
1. 想定 SDK は 3.7.1〜3.10.4。公開の `AddSource` 系 API は 3.10.6 以降なので、**設定は `SerializedObject` の 1 本に絞る**（フォールバックは持たない。見つからなければ中断）
2. 明示する値: `IsActive = true`、`Locked = true`、`SolveInLocalSpace = false`、`FreezeToWorld = false`、`RebakeOffsetsWhenUnfrozen = false`、ソースのオフセット 0、`PositionAtRest` / `RotationAtRest` 0。
   Aim は `AimAxis = (0,0,1)`、`UpAxis = (0,1,0)`、ワールドアップ = Scene Up。`ZeroConstraint()` が型に存在すれば呼ぶ（無くても動く）
3. **事前検証**（アセットを作る前）: 各 Constraint を読み戻し、ソース数・全ソースの Transform / ウェイト・`IsActive`・`FreezeToWorld = false` が想定どおりか確認する。
   さらに `AnimationUtility.GetAnimatableBindings` で `FreezeToWorld` と `Sources.source{k}.Weight` が列挙されるか確認する。1 つでも違えばエラーダイアログを出して中断・巻き戻す
4. 見つからなかったプロパティは `Prop()` が警告を出す（既存方式）

## 8. 生成ウィンドウ（UI）

- アバター指定（既存と同じ自動検出）、Android 警告
- ライト数（1〜3）
- 共通: 位置範囲 X/Z・Y、機能ごとのオン/オフ、同期、追従ボーン候補（チェックボックス。最大 8、既定: 頭 / 胸 / 腰 / 左右の手 / 左右の足）、
  「他の人にもライトを見せる」（既定オン）。**自分の画面**では Culling Mask を PlayerLocal + MirrorReflection にし、他のプレイヤーは照らさない。
  **他の人の画面**では、範囲を絞った Point（`PointRemote`）だけを出し、Culling Mask は Player のみ（その人自身と鏡は照らさない）。
  VRChat のレイヤーでは「ライトの持ち主」と「第三者のアバター」を区別できないので、範囲内の第三者のアバターは照らされる（UI に明記）。オフなら他の人には見えない（同期も 0 bit）
- ライトごと: 種類（切替可 / Point のみ / Directional のみ）、初期位置、既定の種類、既定で点灯、明るさ初期値、最大の明るさ（Point / Directional 別）、範囲（Point）、既定の追従ボーン
- Light の renderMode は ForcePixel（既存グラブライトと同じ）。ForcePixel は照らされる全レンダラーのパスが増えるため負荷に注意と明記
- 表示: 使用 bit 数、Light コンポーネント数（ライトを持つとパフォーマンスランクは大きく下がる。閾値は VRChat の仕様に従う）、
  このリポジトリのシェーダーでは追加ライトの合成が既定で「明るい方」（`_BN_AddLightMode` = Max）のため、弱く見えることがあるというヘルプ
- ボタン: 作成 / 作り直し / 削除。再生成は冪等（既存の `BP_AvatarLights` を Undo 付きで削除して作り直し、コントローラーは上書き）

## 9. エラー処理

- VRC SDK（Constraint）/ Modular Avatar が見つからなければダイアログ
- Humanoid でない・候補ボーンが 1 つも取れない → 中断
- 一部の候補ボーンだけ欠けている → その候補を除いて続行し、ログに出す
- 失敗時の後片付け: 生成全体を 1 つの Undo グループにまとめ、失敗したらグループごと巻き戻す（旧 `BP_AvatarLights` も戻る）。
  コントローラー（Undo できないアセット）は最後に書き込む。Constraint の事前検証と、Modular Avatar 側の設定（Merge Animator の `animator` プロパティ確認・パラメーター・メニュー）を
  すべて先に済ませるので、ここまでで失敗しても旧コントローラーは残る

## 10. 検証計画

この環境に Unity / VRChat SDK はないため、実機でのみ確認できる項目がある。

自動 / 静的:
- C# の構文チェック（ツリー構文解析。**型エラー・名前解決は検出できない**）と、既存ファイルのリファクタ前後の差分レビュー
- Opus による設計レビュー・実装レビュー

実機（Unity + VRChat SDK 3.7.1〜 + Modular Avatar）で行う確認項目:
1. 作成後にエラー・警告が出ないこと、事前検証（§7-3）が通ること
2. Av3 Emulator / Gesture Manager でメニューが出て、各パラメーターで見た目が変わること
3. **X / Y / Z を同時に動かして各軸が独立していること**（C1 の回避が効いていること）
4. VRChat 上で World Fix をオン → 歩いてもライト位置が残ること。向き（Directional）が Bone に追従すること
5. 凍結中に位置を動かしたときの座標系（§4 の仕様どおりか）
6. Bone 切替で one-hot のウェイトが効くこと
7. 既存のグラブライトと同時に入れても衝突しないこと
8. SDK の Build パネルでの Light 数の数え方（非アクティブ分を数えるか）とパフォーマンスランク
9. アバターを非表示→再表示したときの凍結状態、ラジアルを閉じたときに値が残ること

## 11. 既知のリスク・制限

- R1: VRC Constraint のシリアライズ名が想定と違う可能性 → §7 の事前検証で検出し中断する
- R2: World Fix はクライアントごとに凍結した瞬間の位置が異なる。**途中参加・アバター再読み込みしたリモートでは、Fix=true が届いた時点の位置で凍結されるので大きくずれうる**
- R3: パラメーター使用量が大きい（最大 141 bit）。機能オフ・非同期で調整する前提
- R4: ライトを持つとパフォーマンスランクは大きく下がる。Directional は Range が無く、同じインスタンスの全員に影響しうる。視聴者の Shield 設定でライトが無効化されうる。
  他の人の画面では第三者のアバターを完全には避けられない → 範囲を絞った Point だけにして影響を減らし、「他の人に見せない」オプションも用意する
- R5: 位置の分解能は 8 bit。範囲 ±2 m で約 1.6 cm 刻み
- R6: Directional Light をアバターに付けられるかは VRChat のコンポーネント制限に依存する（Point は既存グラブライトで実績あり）。実機で確認する

## 付録 A. Opus レビューの反映内容

| 指摘 | 対応 |
|---|---|
| C1 位置レイヤーが互いを上書き | 採用。軸ごとの入れ子 Transform（§4・§6） |
| I1 ランク / Light 数 | 採用。種類を「片方のみ」にできる（§2・§8）。ランク表記は閾値を断定しない |
| I2 コントローラー共有 | 採用。ファイル名にアバター名（§3） |
| I3 「アバターだけ」の意味 | 採用。UI 名と注意書き、「自分の画面だけ」オプション（§6・§8） |
| I4 フォールバックが死にコード | 採用。SerializedObject 1 本 + 事前検証（§7） |
| I5 ZeroConstraint 未確認 | 採用。プロパティを直接設定、存在すれば呼ぶ（§7） |
| I6 2 軸パペット | 採用。ラジアル 3 本に変更（§5） |
| I7 位置の目印 | 採用。Marker オプション（§4・§6） |
| I8 Bone の Toggle が 0 に戻る | 採用。既定ボーンを index 0（§5） |
| I9 Directional の解釈 | 解釈を明記（§2）。Bone ターゲットのオフセットは将来課題 |

| 影の矛盾 | 影オプションを削除 |
| ヘルパー不足 / using static / Undo | 採用（§3・§9）。リファクタは独立コミット |
| Direct ブレンドツリー最適化 | 将来課題のまま |

## 付録 B. 実装レビュー（Opus）の反映内容

| 指摘 | 対応 |
|---|---|
| `CreateLight` の戻り値の型不一致（コンパイルエラー） | 修正（`GameObject` を返す） |
| 例外時に旧コントローラーが失われる | MA 側の設定を先に済ませ、コントローラーは最後に書く（§9）。MA のプロパティ欠落は `Require` で中断 |
| ボーンの 8 個制限が既定ボーンの並べ替えより先 | 並べ替えてから 8 個に絞る。既定ボーンが候補にない場合は警告 |
| 「自分の画面だけ」でも同期 bit を消費 | 同期を強制オフ（§5）。UI のトグルも無効化 |
| 誤ってコミットされた wheel ファイル | 削除（作業用ツールのダウンロード物。成果物ではない） |
| Remote 状態からの遷移先 | Off へ（§6 と一致） |
| OnGUI 内の直接生成 | `EditorApplication.delayCall` 経由に変更 |
| 削除ボタンがアセットを残す | 仕様として明記（§2）。Undo で戻ったときに参照切れにならないよう残す |
| ボーン候補 UI が 1 行 | 2 行に分割 |
| オフセット・静止姿勢の明示 | `Try` 系で 0 を明示（§7-2） |
| ForcePixel のヘルプ文 | 追加（§8） |
| `AddMenuControl` の同期・保存フラグ | 引数化。Fix / Marker は保存しない |
| 不要フィールド `LightRig.P` | 削除 |
| 前提バージョン | Unity 2022.3 に修正 |

## 付録 C. 実機確認後の修正（v4）

| 実機での指摘 | 対応 |
|---|---|
| 選んだボーンに追従しない（常に腰に固定されて見える） | 原因: 位置がアバター基準で固定で、向きだけがボーンを向く実装だった（Point は向きが見た目に影響しない）。**位置をボーンに付ける**ように変更（Parent → Position Constraint（回転の固定用に Follow は残す）、Bone レイヤーが位置と向きの両方のウェイトを切替、初期位置は「ボーンからのずれ」に） |
| 他プレイヤーにライトが当たらないようにする | 自分の画面では Culling Mask を PlayerLocal + MirrorReflection に限定。他の人の画面用に範囲を絞った `PointRemote`（Culling Mask は Player のみ）を追加し、`IsLocal` で切替。Directional は他の人には出さない。第三者アバターは範囲内なら照らされる制限を明記 |
| ビットパッキングで同期 bit を減らせないか | ボーン番号（Int 8 bit）を 1〜3 bit の Bool に詰める（ParameterDriver、§5）。1 ライト 52 → 47 bit。明るさ・色・位置の量子化は、アニメーターが複雑になる割に効果が小さいので見送り |
| 実装レビュー（Opus）: 位置だけ固定するとアバターの回転でオフセットが回る | 回転も固定（Follow + VRCRotationConstraint、Fix のクリップで同時に切替） |
| 実装レビュー（Opus）: Directional のみのライトが bit を無駄にする | 目印以外は同期しない |
| 実装レビュー（Opus）: 保存済みのボーン番号が範囲外のとき動かない | 範囲外は 0 番へ戻す遷移を追加 |
| 実装レビュー（Opus）: 他の人の画面の範囲が通常の範囲を超えられる | 通常の範囲を上限にする |
| PR レビュー（オーナー）: Directional のみでも目印は他の人に見えるのに、位置・ボーン・固定・色が非同期で、目印が持ち主とずれる | 目印を使うときは、位置・ボーン・固定・色を Directional のみのライトでも同期する（点灯・種類・明るさは非同期のまま） |
| PR レビュー（オーナー）: ワールド固定後も照射方向がボーンに追従する | Fix のクリップで Aim の `FreezeToWorld` も切り替える。検証にも追加。期待動作を §2 に明記 |
