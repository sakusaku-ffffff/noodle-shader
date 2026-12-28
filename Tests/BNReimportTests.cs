// Unity 2022.3 の検証用プロジェクトで Assets/Editor に置き、-executeMethod で実行する。
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NoodleShader.NodeEditor
{
    public static class BNReimportTests
    {
        // Blender 4.3.2 で Principled BSDF をグループ化する前後の JSON を最小化。
        const string Wall = @"{""format"":""blenderport-nodes"",""version"":1,""materials"":[{
            ""name"":""Wall"",""nodes"":[
                {""name"":""Output"",""type"":""ShaderNodeOutputMaterial""},
                {""name"":""Source"",""label"":""Original"",""type"":""ShaderNodeBsdfPrincipled""}],
            ""links"":[{""fromNode"":""Source"",""fromSocket"":""BSDF"",
                        ""toNode"":""Output"",""toSocket"":""Surface""}]}]}";

        public static void Run()
        {
            var folder = "Assets/BNReimport_" + Guid.NewGuid().ToString("N");
            var json = Path.GetTempFileName();
            try
            {
                BNBlenderImport.Result Import(string contents)
                {
                    File.WriteAllText(json, contents);
                    return BNBlenderImport.ImportFile(json, folder, new BNBlenderImport.Options());
                }

                var first = Import(Wall);
                if (first.graphs.Count != 1 || first.graphs[0].links.Count != 1)
                    throw new Exception("初回取り込み失敗 " + string.Join(" / ", first.warnings));
                var graph = first.graphs[0];
                var path = folder + "/Wall.asset";
                var guid = AssetDatabase.AssetPathToGUID(path);
                var snapshot = EditorJsonUtility.ToJson(graph);

                void ExpectSkipped(string contents, string reason)
                {
                    var result = Import(contents);
                    if (result.graphs.Count != 0 || result.warnings.Count == 0 ||
                        AssetDatabase.AssetPathToGUID(path) != guid ||
                        AssetDatabase.LoadAssetAtPath<BNGraph>(path) != graph ||
                        EditorJsonUtility.ToJson(graph) != snapshot)
                        throw new Exception(reason + "で既存グラフを保護できませんでした");
                }

                ExpectSkipped(Wall.Replace("ShaderNodeBsdfPrincipled", "ShaderNodeGroup")
                                  .Replace("BSDF", "Socket_0"), "未対応のノードグループ");
                ExpectSkipped(Wall.Replace("BSDF", "Missing"), "存在しない出力ソケット");
                ExpectSkipped(@"{""format"":""blenderport-nodes"",""version"":1,""materials"":[
                    {""name"":""Wall"",""nodes"":[],""links"":[]}]}", "出力ノードの欠落");

                var updated = Import(Wall.Replace("Original", "New label"));
                if (updated.graphs.Count != 1 || updated.graphs[0] != graph ||
                    AssetDatabase.AssetPathToGUID(path) != guid || graph.links.Count != 1 ||
                    graph.Find(graph.links[0].fromNode)?.label != "New label")
                    throw new Exception("有効な再取り込みに失敗 " + string.Join(" / ", updated.warnings));
                Debug.Log("BNReimportTests OK");
            }
            finally
            {
                File.Delete(json);
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
