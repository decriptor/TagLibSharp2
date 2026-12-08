// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace TagLibSharp2.Tests.Docs;

/// <summary>
/// The C# samples in the repository's Markdown: every <c>```csharp</c> (or <c>cs</c>, <c>c#</c>) block in
/// <c>README.md</c>, <c>CONTRIBUTING.md</c>, <c>src/TagLibSharp2/README.md</c>, <c>examples/README.md</c> and
/// <c>docs/*.md</c>, compiled against the library.
/// </summary>
/// <remarks>
/// <para>
/// An HTML comment on the line before a block's fence sets how the block is tested. It does not show on the rendered
/// page:
/// </para>
/// <list type="table">
/// <item><term>no marker, or <c>&lt;!-- doc-test: compile --&gt;</c></term><description>A program on its own: its
/// <c>using</c> directives, then top-level statements, then any types. It must compile with no error. The implicit
/// usings of an SDK project (<c>System</c>, <c>System.IO</c>, <c>System.Linq</c>, <c>System.Collections.Generic</c>,
/// <c>System.Threading</c>, <c>System.Threading.Tasks</c>) apply, as in a reader's project.</description></item>
/// <item><term><c>&lt;!-- doc-test: run --&gt;</c></term><description>Compiled as above, then run. It must finish without
/// throwing, in a new temporary directory, so it can only read files it writes.</description></item>
/// <item><term><c>&lt;!-- doc-test: fragment --&gt;</c></term><description>Part of a program, which continues an earlier
/// block or elides code: it must parse, but it is not compiled.</description></item>
/// <item><term><c>&lt;!-- doc-test: fails --&gt;</c></term><description>A sample that must not compile: the "before" side
/// of a migration, written against another library.</description></item>
/// <item><term><c>&lt;!-- doc-test: skip reason --&gt;</c></term><description>Not tested, for the reason
/// given.</description></item>
/// </list>
/// </remarks>
public static partial class DocSamples
{
	/// <summary>How a block is tested.</summary>
	public enum Mode { Compile, Run, Fragment, Fails, Skip }

	/// <summary>One C# block: where it is, how it is tested, and its code.</summary>
	public sealed record Sample (string File, int Line, Mode Mode, string Reason, string Code)
	{
		/// <summary>The block's name in a test row: its file, relative to the repository, and the line of its fence.</summary>
		public string Name => $"{File}:{Line}";
	}

	static readonly string[] ImplicitUsings = ["System", "System.IO", "System.Linq", "System.Collections.Generic", "System.Threading", "System.Threading.Tasks"];

	static readonly Lazy<ImmutableArray<MetadataReference>> References = new (FindReferences);

	/// <summary>The repository root: the nearest directory above the test assembly that holds <c>TagLibSharp2.slnx</c>.</summary>
	public static string Root { get; } = FindRoot ();

	/// <summary>Every C# block in the documentation, in file then line order.</summary>
	public static IReadOnlyList<Sample> All { get; } = [.. Files ().SelectMany (Extract)];

	/// <summary>The Markdown files whose samples are tested, relative to <see cref="Root"/>.</summary>
	public static IEnumerable<string> Files () =>
		new[] { "README.md", "CONTRIBUTING.md", Path.Combine ("src", "TagLibSharp2", "README.md"), Path.Combine ("examples", "README.md") }
			.Concat (Directory.EnumerateFiles (Path.Combine (Root, "docs"), "*.md").Order (StringComparer.Ordinal).Select (path => Path.GetRelativePath (Root, path)))
			.Where (path => File.Exists (Path.Combine (Root, path)));

	/// <summary>The C# blocks in <paramref name="relativePath"/>, with the mode each one's marker sets.</summary>
	public static IEnumerable<Sample> Extract (string relativePath) =>
		Extract (relativePath, File.ReadAllLines (Path.Combine (Root, relativePath)));

	/// <summary>The C# blocks in <paramref name="lines"/>, the text of the file <paramref name="relativePath"/>.</summary>
	public static IEnumerable<Sample> Extract (string relativePath, string[] lines)
	{
		var normalized = relativePath.Replace ('\\', '/');
		for (var i = 0; i < lines.Length; i++) {
			var open = AnyOpeningFence ().Match (lines[i]);
			if (!open.Success)
				continue;
			var fenceChar = open.Groups["fence"].Value[0];
			var fenceLength = open.Groups["fence"].Length;
			var language = open.Groups["lang"].Value;
			var isCSharp = language.Equals ("csharp", StringComparison.OrdinalIgnoreCase)
				|| language.Equals ("cs", StringComparison.OrdinalIgnoreCase)
				|| language.Equals ("c#", StringComparison.OrdinalIgnoreCase);
			var start = i;
			var code = isCSharp ? new List<string> () : null;
			var closed = false;
			for (i++; i < lines.Length; i++) {
				if (IsClosingFence (lines[i], fenceChar, fenceLength)) {
					closed = true;
					break;
				}
				code?.Add (lines[i]);
			}
			if (!isCSharp)
				continue;
			if (!closed)
				throw new FormatException ($"{normalized}:{start + 1}: unclosed C# code fence");
			var (mode, reason) = MarkerBefore (normalized, lines, start);
			yield return new (normalized, start + 1, mode, reason, string.Join ('\n', code!));
		}
	}

	static bool IsClosingFence (string line, char fenceChar, int minLength)
	{
		var trimmed = line.Trim ();
		if (trimmed.Length < minLength)
			return false;
		foreach (var ch in trimmed) {
			if (ch != fenceChar)
				return false;
		}
		return true;
	}

	/// <summary>The errors compiling <paramref name="code"/> as a program, or none.</summary>
	public static IReadOnlyList<string> CompileErrors (string code, out byte[]? assembly)
	{
		var compilation = Compilation (code);
		using var output = new MemoryStream ();
		var emitted = compilation.Emit (output);
		assembly = emitted.Success ? output.ToArray () : null;
		return [.. emitted.Diagnostics.Where (d => d.Severity == DiagnosticSeverity.Error).Select (d => $"{d.Id} {d.GetMessage (System.Globalization.CultureInfo.InvariantCulture)} at {d.Location.GetLineSpan ().StartLinePosition}")];
	}

	/// <summary>The syntax errors in <paramref name="code"/>, parsed as a program, or none.</summary>
	public static IReadOnlyList<string> SyntaxErrors (string code) =>
		[.. Parse (code).GetDiagnostics ().Where (d => d.Severity == DiagnosticSeverity.Error).Select (d => $"{d.Id} {d.GetMessage (System.Globalization.CultureInfo.InvariantCulture)}")];

	/// <summary>
	/// Runs a compiled sample's entry point in a collectible load context, in a new temporary directory, and returns what
	/// it threw, or null.
	/// </summary>
	public static Exception? Run (byte[] assembly)
	{
		var directory = Directory.CreateTempSubdirectory ("taglibsharp2-doc-");
		var context = new AssemblyLoadContext ("doc-sample", isCollectible: true);
		var previous = Environment.CurrentDirectory;
		try {
			Environment.CurrentDirectory = directory.FullName;
			var entry = context.LoadFromStream (new MemoryStream (assembly)).EntryPoint!;
			var result = entry.Invoke (null, entry.GetParameters ().Length == 0 ? null : [Array.Empty<string> ()]);
			if (result is Task task)
				task.GetAwaiter ().GetResult ();
			return null;
		} catch (TargetInvocationException ex) {
			return ex.InnerException ?? ex;
		} catch (Exception ex) when (ex is not UnitTestAssertException) {
			return ex;
		} finally {
			Environment.CurrentDirectory = previous;
			context.Unload ();
			try {
				directory.Delete (recursive: true);
			} catch (IOException) {
			} catch (UnauthorizedAccessException) {
			}
		}
	}

	static CSharpCompilation Compilation (string code) =>
		CSharpCompilation.Create (
			"DocSample",
			[Parse (code), CSharpSyntaxTree.ParseText (string.Concat (ImplicitUsings.Select (u => $"global using {u};\n")), Options)],
			References.Value,
			new CSharpCompilationOptions (OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));

	static readonly CSharpParseOptions Options = new (LanguageVersion.Latest);

	static SyntaxTree Parse (string code) => CSharpSyntaxTree.ParseText (code, Options);

	// The framework the test host runs on, and the library.
	static ImmutableArray<MetadataReference> FindReferences () =>
		[.. ((string)AppContext.GetData ("TRUSTED_PLATFORM_ASSEMBLIES")!).Split (Path.PathSeparator)
			.Where (path => Path.GetFileName (path).StartsWith ("System.", StringComparison.Ordinal) || Path.GetFileName (path) is "mscorlib.dll" or "netstandard.dll")
			.Append (typeof (TagLibSharp2.Core.MediaFile).Assembly.Location)
			.Distinct (StringComparer.Ordinal)
			.Select (path => MetadataReference.CreateFromFile (path))];

	static (Mode, string) MarkerBefore (string relativePath, string[] lines, int fence)
	{
		// An HTML comment that names doc-test with a mode this class does not know is an error, not a silent compile.
		var previous = fence - 1;
		while (previous >= 0 && lines[previous].Trim ().Length == 0)
			previous--;
		var marker = previous >= 0 ? Marker ().Match (lines[previous]) : Match.Empty;
		if (!marker.Success && previous >= 0
			&& lines[previous].TrimStart ().StartsWith ("<!--", StringComparison.Ordinal)
			&& lines[previous].Contains ("doc-test", StringComparison.Ordinal))
			throw new FormatException ($"{relativePath}:{previous + 1}: not a doc-test marker this test knows: {lines[previous].Trim ()}");
		if (!marker.Success)
			return (Mode.Compile, "");
		var reason = marker.Groups["reason"].Value.Trim ();
		return (marker.Groups["mode"].Value switch {
			"run" => Mode.Run,
			"fragment" => Mode.Fragment,
			"fails" => Mode.Fails,
			"skip" => Mode.Skip,
			_ => Mode.Compile,
		}, reason);
	}

	static string FindRoot ()
	{
		for (var directory = new DirectoryInfo (AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
			if (File.Exists (Path.Combine (directory.FullName, "TagLibSharp2.slnx")))
				return directory.FullName;
		}

		throw new InvalidOperationException ("No TagLibSharp2.slnx above " + AppContext.BaseDirectory);
	}

	[GeneratedRegex (@"^\s*(?<fence>`{3,}|~{3,})\s*(?<lang>[^\s`]*)(?:\s+[^`]*)?$")]
	private static partial Regex AnyOpeningFence ();

	[GeneratedRegex (@"^\s*<!--\s*doc-test:\s*(?<mode>compile|run|fragment|fails|skip)(?=\s|-->)(?<reason>(?:(?!-->).)*?)\s*-->\s*$")]
	private static partial Regex Marker ();
}
