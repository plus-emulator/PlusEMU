using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Plus.Tests;

public sealed class GameServiceBoundaryTests
{
    [Fact]
    public void TypesThatSendPacketsDelegateDapperQueriesToStores()
    {
        string[] roots = ["HabboHotel", "Plugins", "Core", "Utilities", "Communication/Packets/Outgoing", "Plus.Game"];
        var types = roots.SelectMany(root => Directory.EnumerateFiles(HabbiconPacketTests.Repo(root), "*.cs", SearchOption.AllDirectories))
            .SelectMany(Inspect)
            .GroupBy(part => part.Type)
            .ToArray();

        Assert.Contains(types, type => type.Key == "Plus.HabboHotel.Rooms.RoomManager" && type.Any(part => part.Sends));
        Assert.Contains(types, type => type.Key == "Plus.HabboHotel.Rooms.RoomDefinitionStore" && type.Any(part => part.Queries));
        Assert.All(types, type =>
        {
            var mixed = type.Any(part => part.Sends) && type.Any(part => part.Queries);
            Assert.False(mixed, $"{type.Key} sends packets and calls Dapper.");
        });
    }

    private static IEnumerable<(string Type, bool Sends, bool Queries)> Inspect(string path)
    {
        var source = File.ReadAllText(path);

        if (!source.Contains("Dapper", StringComparison.Ordinal) && !source.Contains("Send", StringComparison.Ordinal)) {
            yield break;
        }

        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var importsDapper = root.Usings.Any(import => import.Name?.ToString() == "Dapper");

        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>()) {
            var scope = type.Ancestors().Reverse().Select(node => node switch
            {
                BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(),
                TypeDeclarationSyntax outer => outer.Identifier.Text,
                _ => null
            }).OfType<string>();
            var name = string.Join(".", scope.Append(type.Identifier.Text));
            var calls = type.DescendantNodes(node => node == type || node is not TypeDeclarationSyntax)
                .OfType<InvocationExpressionSyntax>().Select(call => call.Expression switch
                {
                    MemberAccessExpressionSyntax method => method.Name.Identifier.Text,
                    MemberBindingExpressionSyntax method => method.Name.Identifier.Text,
                    SimpleNameSyntax method => method.Identifier.Text,
                    _ => string.Empty
                }).ToArray();

            var sends = calls.Any(method => method.StartsWith("Send", StringComparison.Ordinal));
            var queries = importsDapper && calls.Any(method =>
                method.StartsWith("Query", StringComparison.Ordinal) || method.StartsWith("Execute", StringComparison.Ordinal));

            yield return (name, sends, queries);
        }
    }
}
