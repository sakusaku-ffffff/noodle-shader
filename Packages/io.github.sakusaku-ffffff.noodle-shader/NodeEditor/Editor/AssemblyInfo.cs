// パッケージ化で専用のアセンブリになったため、Assets/Editor に置くテスト（Tests/BNReimportTests.cs）から
// 内部のメンバーにも届くようにする
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
