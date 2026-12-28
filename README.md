# Noodle Shader

Blender のシェーダーノードと同じ感覚で、Unity 上でノードをつないでマテリアル（シェーダー）を作るエディタ拡張です。
VRChat 向け（Unity 2022.3 / Built-in レンダーパイプライン / PC）で、アバターにもワールドにも使えます。

A node-based shader editor for Unity that works like Blender's shader nodes.
Made for VRChat (Unity 2022.3, Built-in Render Pipeline, PC). The UI is in Japanese with English labels.

## できること

- Blender と同じ操作（Shift+A、Ctrl+J、H など）でノードをつなぐと、`.shader` と `.mat` を自動で作って更新します
- テクスチャ・数式・カラー・ベクトル系のノードは Cycles と同じ計算です（Blender でベイクした結果と照合済み）
- プリンシプル BSDF、トゥーン BSDF、アウトラインなど、アバター向けの表現にも使えます
- Blender のマテリアルを JSON に書き出して取り込めます（`NodeEditor/BlenderExport/bn_export.py`）
- ワールド向けにライトマップ・指向性ライトマップ・Meta パスに対応しています

## 導入（VCC）

1. [リスティングのページ](https://sakusaku-ffffff.github.io/noodle-shader/) を開き、**Add to VCC** を押します
   （手動で追加する場合は VCC の Settings > Packages > Add Repository に `https://sakusaku-ffffff.github.io/noodle-shader/index.json` を入れます）
2. VCC でプロジェクトを開き、**Noodle Shader** を追加します
3. Unity の Project ウィンドウで右クリック → **作成 > Noodle Shader > ノードマテリアル**
4. できたアセットをダブルクリックするとノードエディタが開きます

VCC を使わない場合は、[Releases](https://github.com/sakusaku-ffffff/noodle-shader/releases) の `.unitypackage` か `.zip` を使ってください。

詳しい使い方・ノード一覧・Blender との違いは [NodeEditor/README_ja.md](Packages/io.github.sakusaku-ffffff.noodle-shader/NodeEditor/README_ja.md) にあります。

## 動作環境

- Unity 2022.3（VRChat SDK 3.7 以降が使う版）
- Built-in レンダーパイプライン、PC（Android / Quest は対象外）
- Blender からの取り込みを使う場合: Blender 4.3 以降（5.0.1 でテスト）
- アバター用ツール（**Tools > Noodle Shader > アバター内蔵ライト** など）を使う場合: VRChat Avatars SDK と Modular Avatar

## 旧版（BlenderPort）からの移行

以前 `Assets/BlenderPort` に置いて使っていた場合:

1. Unity を閉じて、`Assets/BlenderPort` の中の **ツール本体** だけを消します: `Editor/`、`NodeEditor/Editor/`、`NodeEditor/Shaders/`、`NodeEditor/BlenderExport/`、`NodeEditor/Samples/`、`LICENSE`（とそれぞれの `.meta`）
   自分で作ったグラフ・シェーダー・マテリアル（取り込み先の初期値は `Assets/BlenderPort` でした）は消さないでください
2. VCC で Noodle Shader を追加して Unity を開きます
3. 起動時に古いノードシェーダーが自動で作り直され、インクルードのパスが新しい場所に変わります。グラフのないシェーダーも書き換えます

シェーダーの内部名（`BlenderPort/Nodes/…`）は、既存のものはそのまま残ります。新しく作るものは `NoodleShader/Nodes/…` になります。

## ライセンス

[Apache License 2.0](LICENSE)。`NodeEditor/Shaders` の一部は Cycles（Apache-2.0, Copyright Blender Foundation）からの移植です。詳しくは [NOTICE](NOTICE) を見てください。

このツールで作ったシェーダーは `NodeEditor/Shaders` のファイルを読み込みます。アバターやワールドと一緒にシェーダーを配布するときは、それらのファイルの先頭にある著作権表示を消さずに、LICENSE と NOTICE も同梱してください。作ったマテリアルやテクスチャそのものの権利はあなたのものです。

## 名前について

Blender は Blender Foundation の登録商標です。このプロジェクトは Blender Foundation とは関係がなく、公認も受けていません。「Blender」は対応している形式を説明するためだけに使っています。
Unity は Unity Technologies、VRChat は VRChat Inc. の商標です。

## 開発について

コードの多くは AI（Claude）と一緒に書いています。不具合や要望は [Issues](https://github.com/sakusaku-ffffff/noodle-shader/issues) へどうぞ。
