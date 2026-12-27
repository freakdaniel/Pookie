using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Pookie.Documentation.Tests;

public sealed class DocumentationTests
{
    [Fact]
    public void ProductAndToolApisHaveXmlDocumentation()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Pookie.slnx"))) root = root.Parent;
        Assert.NotNull(root);

        var trees = new List<SyntaxTree>();
        foreach (var folder in new[] { "src", "tools", "scripts" })
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root.FullName, folder), "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root.FullName, path);
                if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")) continue;
                trees.Add(Parse(File.ReadAllText(path), relative, "POOKIE_LINUX"));
            }
        }

        // Reuse trees without conditional directives across platform configurations.
        var errors = Check(trees).ToHashSet();
        foreach (var symbols in new string[][] { ["POOKIE_WINDOWS", "WINDOWS"], ["POOKIE_MACOS"], ["POOKIE_LINUX", "POOKIE_NATIVE_AOT"] })
        {
            var platform = trees.Select(tree => tree.GetRoot().ContainsDirectives
                ? Parse(tree.GetText().ToString(), tree.FilePath, symbols) : tree);
            errors.UnionWith(Check(platform, conditionalOnly: true));
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors.Order()));
    }

    [Fact]
    public void DetectsMissingAndEmptyDescriptionsEvenInsideInternalTypes()
    {
        var errors = Check([Parse("""
            internal interface IReader { int Size { get; } }
            internal class Reader
            {
                /// <summary>Reads <paramref name="count"/></summary>
                /// <returns> </returns>
                public T Read<T>(int count) => throw new System.NotSupportedException();
                public event System.Action Changed;
                public int Field;
            }
            """)]).ToArray();
        foreach (var expected in new[] { "Size: summary", "Read: param count", "Read: typeparam T", "Read: returns",
                     "Read: exception NotSupportedException", "Changed: summary", "Field: summary" })
            Assert.Contains(errors, error => error.EndsWith(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void ChecksPrimaryConstructorsEnumValuesAndDelegateSignatures()
    {
        var errors = Check([Parse("""
            /// <summary>Track metadata</summary>
            public record Track(string Title);
            internal enum State { Playing }
            /// <summary>Reads a title</summary>
            public delegate string GetTitle();
            internal class Cache
            {
                /// <inheritdoc/>
                public void Clear() { }
            }
            """)]).ToArray();
        Assert.Contains(errors, error => error.EndsWith("Track: param Title", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.EndsWith("Playing: summary", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.EndsWith("GetTitle: returns", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.EndsWith("Clear: inheritdoc without a base declaration", StringComparison.Ordinal));
    }

    [Fact]
    public void AcceptsSharedPartialDocumentationAndOverrides()
    {
        Assert.Empty(Check([Parse("""
            /// <summary>Reads a payload</summary>
            /// <param name="data">Input bytes</param>
            public partial class Reader(byte[] data) { }
            public partial class Reader
            {
                /// <inheritdoc/>
                public override string ToString() => data.Length.ToString();
                private void Reset() { }
            }
            """)]));
    }

    [Fact]
    public void ChecksGuardsButIgnoresHandledExceptionsAndNestedFunctions()
    {
        var errors = Check([Parse("""
            internal class Example
            {
                /// <summary>Validates an input</summary>
                /// <param name="value">Input string</param>
                public void Validate(string value)
                {
                    System.ArgumentNullException.ThrowIfNull(value);
                    try { throw new System.FormatException(); }
                    catch (System.FormatException) { }
                    void Local() => throw new System.NotSupportedException();
                }
            }
            """)]);
        Assert.EndsWith("Validate: exception ArgumentNullException", Assert.Single(errors));
    }

    private static SyntaxTree Parse(string code, string path = "", params string[] symbols) =>
        CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose,
            preprocessorSymbols: symbols), path);

    private static IEnumerable<string> Check(IEnumerable<SyntaxTree> trees, bool conditionalOnly = false)
    {
        var compilation = CSharpCompilation.Create("Documentation", trees,
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (conditionalOnly && !tree.GetRoot().ContainsDirectives) continue;
            var model = compilation.GetSemanticModel(tree);
            foreach (var member in tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                if (!member.Modifiers.Any(SyntaxKind.PublicKeyword) && !member.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                    && member.Parent is not (InterfaceDeclarationSyntax or EnumDeclarationSyntax)) continue;
                var symbol = member is BaseFieldDeclarationSyntax field
                    ? model.GetDeclaredSymbol(field.Declaration.Variables.First()) : model.GetDeclaredSymbol(member);
                if (symbol?.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected
                    or Accessibility.ProtectedOrInternal or Accessibility.ProtectedAndInternal)) continue;

                var line = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                foreach (var error in CheckMember(member, symbol, model))
                    yield return $"{tree.FilePath}({line}) {symbol.Name}: {error}";
            }
        }
    }

    private static IEnumerable<string> CheckMember(MemberDeclarationSyntax member, ISymbol symbol, SemanticModel model)
    {
        // Roslyn merges the documentation of partial declarations and resolves XML references.
        var xml = symbol.GetDocumentationCommentXml();
        var doc = string.IsNullOrWhiteSpace(xml) || !xml.TrimStart().StartsWith("<member", StringComparison.Ordinal)
            ? new XElement("member") : XElement.Parse(xml);
        var inherit = doc.Element("inheritdoc");
        if (inherit == null)
        {
            if (!HasText(doc.Element("summary"))) yield return "summary";
            foreach (var parameter in member.ChildNodes().OfType<BaseParameterListSyntax>().SelectMany(list => list.Parameters))
            {
                var name = parameter.Identifier.ValueText;
                if (!doc.Elements("param").Any(tag => (string?)tag.Attribute("name") == name && HasText(tag)))
                    yield return $"param {name}";
            }
            foreach (var parameter in member.ChildNodes().OfType<TypeParameterListSyntax>().SelectMany(list => list.Parameters))
            {
                var name = parameter.Identifier.ValueText;
                if (!doc.Elements("typeparam").Any(tag => (string?)tag.Attribute("name") == name && HasText(tag)))
                    yield return $"typeparam {name}";
            }
            var method = symbol as IMethodSymbol ?? (symbol as INamedTypeSymbol)?.DelegateInvokeMethod;
            if (method is { ReturnsVoid: false } && !HasText(doc.Element("returns"))) yield return "returns";
        }
        else if (inherit.Attribute("cref") == null && !symbol.IsOverride &&
                 symbol.ContainingType?.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax { BaseList: not null }) != true)
            yield return "inheritdoc without a base declaration";

        foreach (var exception in ThrownExceptions(member, model).Distinct())
            if (!doc.Elements("exception").Any(tag => ((string?)tag.Attribute("cref"))?.Split('.', ':').Last() == exception && HasText(tag)))
                yield return $"exception {exception}";
    }

    private static bool HasText(XElement? element) => element != null &&
        (!string.IsNullOrWhiteSpace(element.Value) || element.Descendants().Any(e => e.Name.LocalName is "see" or "paramref" or "typeparamref"));

    private static IEnumerable<string> ThrownExceptions(MemberDeclarationSyntax member, SemanticModel model)
    {
        foreach (var node in member.DescendantNodes(n => n == member ||
                     n is not (MemberDeclarationSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            var name = node switch
            {
                ThrowStatementSyntax { Expression: ObjectCreationExpressionSyntax or InvocationExpressionSyntax } statement =>
                    model.GetTypeInfo(statement.Expression).Type?.Name,
                ThrowExpressionSyntax e => model.GetTypeInfo(e.Expression).Type?.Name,
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call } =>
                    call.Name.Identifier.ValueText switch
                    {
                        "ThrowIfCancellationRequested" => "OperationCanceledException",
                        var guard when guard.StartsWith("ThrowIf", StringComparison.Ordinal)
                            && call.Expression.ToString().EndsWith("Exception", StringComparison.Ordinal) =>
                            call.Expression.ToString().Split('.').Last(),
                        _ => null
                    },
                _ => null
            };
            if (string.IsNullOrEmpty(name)) continue;
            if (node.Ancestors().OfType<TryStatementSyntax>().Any(t => t.Block.Span.Contains(node.Span) &&
                t.Catches.Any(c => Handles(c, name)))) continue;
            yield return name;
        }
    }

    private static bool Handles(CatchClauseSyntax clause, string exception)
    {
        if (clause.Filter != null) return false;
        var caught = clause.Declaration?.Type.ToString().Split('.').Last();
        return caught is null or "Exception" || caught == exception;
    }
}
