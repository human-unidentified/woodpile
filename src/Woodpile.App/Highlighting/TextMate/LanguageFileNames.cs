using TextMateSharp.Grammars;

namespace Woodpile.App.Highlighting.TextMate;

/// <summary>
/// Finds the grammar of a file. The library knows the extensions. It does not give the full file
/// names of the grammar packages, so they are here.
/// </summary>
internal sealed class LanguageFileNames
{
    private static readonly (string Scope, string[] Names)[] FullNames =
    [
        ("source.dockerfile", ["Dockerfile", "Containerfile"]),
        ("source.groovy", ["Jenkinsfile"]),
        ("source.makefile", ["Makefile", "GNUmakefile", "OCamlMakefile"]),
        ("source.js", ["jakefile"]),
        ("source.json", ["composer.lock", ".watchmanconfig"]),
        ("source.ini", ["gitconfig", ".env"]),
        ("source.python", ["Snakefile", "SConstruct", "SConscript"]),
        ("source.ruby",
        [
            "Rakefile", "Gemfile", "Guardfile", "Podfile", "Capfile", "Cheffile", "Hobofile", "Vagrantfile",
            "Appraisals", "Rantfile", "Berksfile", "Thorfile", "Puppetfile", "Dangerfile", "Brewfile", "Fastfile",
            "Appfile", "Deliverfile", "Matchfile", "Scanfile", "Snapfile", "Gymfile",
        ]),
        ("source.shell",
        [
            "APKBUILD", "PKGBUILD", ".envrc", ".hushlogin", "zshrc", "zshenv", "zlogin", "zprofile", "zlogout",
        ]),
    ];

    private static readonly (string Scope, string[] Extensions)[] MoreExtensions =
    [
        ("source.ts", [".mts", ".cts"]),
        ("text.xml", [".config", ".resx", ".slnx", ".manifest", ".ps1xml"]),
    ];

    private static readonly (string Prefix, string Scope)[] Prefixes =
    [
        ("Dockerfile.", "source.dockerfile"),
        ("Containerfile.", "source.dockerfile"),
        ("Jenkinsfile.", "source.groovy"),
    ];

    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _extensions = new(StringComparer.OrdinalIgnoreCase);

    public LanguageFileNames(RegistryOptions options)
    {
        foreach (var definition in options.GetAvailableGrammarDefinitions())
        {
            foreach (var language in definition.Contributes.Languages)
            {
                var scope = definition.Contributes.Grammars.FirstOrDefault(g => g.Language == language.Id)?.ScopeName;
                if (scope is not null)
                {
                    foreach (var extension in language.Extensions ?? [])
                    {
                        _extensions.TryAdd(extension, scope);
                    }
                }
            }
        }

        // The XML grammar claims .mod for DTD modules. A go.mod file is more common, and it is not XML.
        _extensions.Remove(".mod");

        foreach (var (scope, extensions) in MoreExtensions)
        {
            foreach (var extension in extensions)
            {
                _extensions[extension] = scope;
            }
        }

        foreach (var (scope, names) in FullNames)
        {
            foreach (var name in names)
            {
                _names[name] = scope;
            }
        }
    }

    public string? ScopeFor(string path)
    {
        var name = Path.GetFileName(path);
        if (_names.TryGetValue(name, out var scope))
        {
            return scope;
        }

        if (path.Replace('\\', '/').EndsWith(".git/config", StringComparison.OrdinalIgnoreCase))
        {
            return "source.ini";
        }

        // The longest extension wins: "a.csproj.user" before ".user".
        for (var dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            if (_extensions.TryGetValue(name[dot..], out scope))
            {
                return scope;
            }
        }

        return Prefixes.FirstOrDefault(p => name.StartsWith(p.Prefix, StringComparison.OrdinalIgnoreCase)).Scope;
    }
}
