# Noodle Shader

Blender 風のノードでシェーダーを作成する Unity 拡張です。VRChat のアバター・ワールドに対応。
ノード接続時に `.shader` と `.mat` を自動生成・更新。

A Blender-style shader editor for VRChat avatars and worlds. Unity 2022.3, Built-in Render Pipeline, PC. Japanese UI with English labels.

[VCCに追加](https://sakusaku-ffffff.github.io/noodle-shader/) · [操作ガイド・ノード一覧](Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/README_ja.md) · [リリース一覧](https://github.com/sakusaku-ffffff/noodle-shader/releases)

## 動作環境

| 項目 | 対応環境 |
| --- | --- |
| Unity | 2022.3 · VRChat SDK 3.7 以降で使用 |
| 描画方式 | Built-in Render Pipeline |
| 対象端末 | PC · Android・Quest 非対応 |
| Blender 取り込み | Blender 4.3 以降 · 5.0.1 で動作確認済み |
| アバター用ツール | VRChat Avatars SDK と Modular Avatar が必要 |

## VCC 導入手順

BlenderPort 利用時は[移行手順](#blenderport-移行手順)を確認して下さい。

1. [導入ページ](https://sakusaku-ffffff.github.io/noodle-shader/)で **VCCに追加** を選択。VCC でリポジトリ追加を承認。
2. VCC で対象プロジェクトを開き、**Noodle Shader** を追加。
3. Unity の **Project** で右クリック。**作成 → Noodle Shader → ノードマテリアル** を選択。
4. 作成したアセットをダブルクリック。ノードエディタが起動。

<details>
<summary>手動追加・直接ダウンロード</summary>

**手動追加** — VCC で **Settings → Packages → Add Repository** を選択。下記 URL を貼り付け。

```text
https://sakusaku-ffffff.github.io/noodle-shader/index.json
```

**VCC 不使用** — [リリース一覧](https://github.com/sakusaku-ffffff/noodle-shader/releases) から `.unitypackage` または `.zip` をダウンロード。

</details>

## 機能一覧

| 用途 | 機能 |
| --- | --- |
| ノード編集 | `Shift+A` で追加、`Ctrl+J` でフレーム化、`H` で折り畳み |
| アバター | プリンシプル BSDF、トゥーン BSDF、アウトライン |
| アバター内蔵ライト | **Tools → Noodle Shader → アバター内蔵ライト** |
| ワールド | ライトマップ、指向性ライトマップ、Meta パス |
| Blender 取り込み | [bn_export.py](Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/BlenderExport/bn_export.py) でマテリアルを JSON 出力。Unity で読み込み |
| ノード計算 | テクスチャ・数式・カラー・ベクトル系は Cycles と同じ計算式。Blender のベイク結果と照合済み |

## BlenderPort 移行手順

`Assets/BlenderPort` は旧版の標準取り込み先です。
**自作のグラフ・シェーダー・マテリアルは残して下さい。**

1. Unity を終了。
2. `Assets/BlenderPort` 内で下記項目だけを削除。各項目の `.meta` も削除。
   - `Editor/`
   - `NodeEditor/Editor/`
   - `NodeEditor/Shaders/`
   - `NodeEditor/BlenderExport/`
   - `NodeEditor/Samples/`
   - `LICENSE`
3. VCC で **Noodle Shader** を追加。Unity を起動。

起動時に旧版のノードシェーダーを自動再構築。インクルードパスも自動更新。グラフが無いシェーダーは直接書き換えます。

| シェーダー | 内部名 |
| --- | --- |
| 既存 | `BlenderPort/Nodes/…` を維持 |
| 新規 | `NoodleShader/Nodes/…` |

## ライセンス・再配布

[Apache License 2.0](LICENSE) · [NOTICE](NOTICE)

`NodeEditor/Shaders` の一部は Cycles から移植。Copyright 2011-2022 Blender Foundation

生成シェーダーは `NodeEditor/Shaders` 内のファイルを参照します。

### アバター・ワールド配布時の注意

シェーダー同梱時は次の 2 点を確認。

- 参照ファイル先頭の著作権表示を残して下さい。
- `LICENSE` と `NOTICE` を同梱して下さい。

自作マテリアル・テクスチャの権利は制作者に帰属します。

## 商標

Blender は Blender Foundation の登録商標です。名称の使用は対応形式の説明に限定。
本プロジェクトは同財団と無関係です。同財団の公認も受けていません。

Unity は Unity Technologies の商標です。VRChat は VRChat Inc. の商標です。

## 開発・問い合わせ

コードの多くは Claude と共同開発。不具合報告・機能要望は [Issues](https://github.com/sakusaku-ffffff/noodle-shader/issues) へ。
