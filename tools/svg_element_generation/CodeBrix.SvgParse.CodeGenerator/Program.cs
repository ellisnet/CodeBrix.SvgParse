using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeBrix.SvgParse.CodeGenerator;

/// <summary>
/// Entry point: regenerates src/CodeBrix.SvgParse/Generated from the library's own sources.
/// </summary>
internal static class Program
{
    private const string LibraryRelativePath = "src/CodeBrix.SvgParse";

    private static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            Console.Error.WriteLine("usage: dotnet run --project tools/svg_element_generation/CodeBrix.SvgParse.CodeGenerator");
            return 2;
        }

        try
        {
            var library = Path.Combine(FindRepositoryRoot(), LibraryRelativePath);
            var output = Path.Combine(library, "Generated");
            var sources = Generate(library, output);
            Write(output, sources);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    // Compiles the hand-written sources in memory, generates from them, and checks that the
    // result compiles before anything on disk is touched.
    private static SortedDictionary<string, string> Generate(string library, string output)
    {
        var excluded = new[] { output, Path.Combine(library, "bin"), Path.Combine(library, "obj") }
            .Select(d => Path.GetFullPath(d) + Path.DirectorySeparatorChar)
            .ToList();
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest,
            preprocessorSymbols: ["NET", "NET10_0", "NET10_0_OR_GREATER"]);

        // The order decides which class is registered first when two share an element name, and
        // the order of a partial class's properties (so of attributes in serialized documents),
        // so it must not depend on the operating system or the file system.
        var trees = Directory.GetFiles(library, "*.cs", SearchOption.AllDirectories)
            .Where(f => !excluded.Any(d => Path.GetFullPath(f).StartsWith(d, StringComparison.Ordinal)))
            .OrderBy(f => Path.GetRelativePath(library, f).Replace('\\', '/'), StringComparer.OrdinalIgnoreCase)
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), parseOptions, f))
            .ToList();

        // The .NET runtime and CodeBrix.StyleSheetParse, without the tool itself or Roslyn.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Where(p => !Path.GetFileName(p).StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
                        && Path.GetFileNameWithoutExtension(p) != typeof(Program).Assembly.GetName().Name)
            .Select(p => MetadataReference.CreateFromFile(p));

        var compilation = CSharpCompilation.Create("CodeBrix.SvgParse", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var sources = SvgElementCodeGenerator.Generate(compilation);
        if (sources.Count == 0) throw new InvalidOperationException("Nothing was generated: no [ElementFactory] class found.");

        var errors = compilation
            .AddSyntaxTrees(sources.Select(s => CSharpSyntaxTree.ParseText(s.Value, parseOptions, s.Key)))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Take(20)
            .ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException("Nothing was written, because the library does not compile with the " +
                "generated code:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return sources;
    }

    private static void Write(string output, SortedDictionary<string, string> sources)
    {
        Directory.CreateDirectory(output);

        var changed = 0;
        foreach (var (name, text) in sources)
        {
            var path = Path.Combine(output, name);
            if (File.Exists(path) && File.ReadAllText(path) == text) continue;
            File.WriteAllText(path, text);
            changed++;
        }

        var stale = Directory.GetFiles(output, "*.g.cs").Where(f => !sources.ContainsKey(Path.GetFileName(f))).ToList();
        stale.ForEach(File.Delete);

        Console.WriteLine($"{sources.Count} files in {output}: {changed} written, {stale.Count} deleted.");
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, LibraryRelativePath, "CodeBrix.SvgParse.csproj")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Run this from inside the CodeBrix.SvgParse repository.");
    }
}
