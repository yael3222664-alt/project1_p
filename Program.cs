using System;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

class Program
{
    static async Task<int> Main(string[] args)
    {
        // פונקציה שממירה ערכי טקסט לבוליאני
        static bool ParseBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            switch (value.Trim().ToLowerInvariant())
            {
                case "true":
                case "t":
                case "yes":
                case "y":
                case "1":
                    return true;
                case "false":
                case "f":
                case "no":
                case "n":
                case "0":
                    return false;
                default:
                    throw new ArgumentException($"Invalid boolean value: {value}");
            }
        }

        // Options
        var languagesOption = new Option<string[]>(
            new[] { "-l", "--language" },
            "Languages to include (e.g., cs js). Use 'all' to include all files.")
        {
            IsRequired = true,
            Arity = ArgumentArity.OneOrMore
        };

        var outputOption = new Option<string>(
            new[] { "-o", "--output" },
            "Output file path")
        {
            IsRequired = true
        };

        var noteOption = new Option<bool>(
            new[] { "-n", "--note" },
            parseArgument: result =>
            {
                if (result.Tokens.Count == 0)
                    return true; // אם רק נכתב -n בלי ערך -> true
                return ParseBool(result.Tokens.First().Value);
            },
            description: "Include source file notes"
        )
        {
            Arity = ArgumentArity.ZeroOrOne
        };

        var removeEmptyLinesOption = new Option<bool>(
            new[] { "-r", "--remove-empty-lines" },
            parseArgument: result =>
            {
                if (result.Tokens.Count == 0)
                    return true;
                return ParseBool(result.Tokens.First().Value);
            },
            description: "Remove empty lines"
        )
        {
            Arity = ArgumentArity.ZeroOrOne
        };

        var authorOption = new Option<string>(
            new[] { "-a", "--author" },
            "Author name");

        var sortOption = new Option<string>(
            new[] { "-s", "--sort" },
            "Sort by 'name' or 'type'");

        var bundleCommand = new Command("bundle", "Bundle multiple code files into one.");
        bundleCommand.AddOption(languagesOption);
        bundleCommand.AddOption(outputOption);
        bundleCommand.AddOption(noteOption);
        bundleCommand.AddOption(removeEmptyLinesOption);
        bundleCommand.AddOption(authorOption);
        bundleCommand.AddOption(sortOption);

        // Bind handler
        bundleCommand.SetHandler((string[] languages, string output, bool note, bool removeEmptyLines, string author, string sort) =>
        {
            BundleFiles(languages, output, note, removeEmptyLines, author, sort);
        }, languagesOption, outputOption, noteOption, removeEmptyLinesOption, authorOption, sortOption);

        var rspCommand = new Command("create-rsp", "Create a response file for the bundle command.");
        rspCommand.SetHandler(() =>
        {
            Console.WriteLine("Enter response file name:");
            string rspFile = Console.ReadLine() ?? "bundle.rsp";

            string[] prompts = {
                "Languages (cs js OR cs,js OR 'all'):",
                "Output file:",
                "Include notes? (true/false/yes/no/y/n):",
                "Remove empty lines? (true/false/yes/no/y/n):",
                "Author:",
                "Sort (name/type):"
            };

            var inputs = new string[prompts.Length];
            for (int i = 0; i < prompts.Length; i++)
            {
                Console.WriteLine(prompts[i]);
                inputs[i] = Console.ReadLine() ?? "";
            }

            var normalizedLanguages = inputs[0].Replace(',', ' ').Trim();
            var line = $"bundle -l {normalizedLanguages} -o \"{inputs[1]}\" -n {inputs[2]} -r {inputs[3]} -a \"{inputs[4]}\" -s {inputs[5]}";
            File.WriteAllText(rspFile, line + Environment.NewLine, Encoding.UTF8);
            Console.WriteLine($"Response file '{rspFile}' created with: {line}");
        });

        var rootCommand = new RootCommand("BundleTool CLI")
        {
            bundleCommand,
            rspCommand
        };

        return await rootCommand.InvokeAsync(args);
    }

    static void BundleFiles(string[] languages, string output, bool note, bool removeEmptyLines, string author, string sort)
    {
        try
        {
            var langList = (languages ?? Array.Empty<string>())
                .SelectMany(s => (s ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToArray();

            if (langList.Length == 0)
            {
                Console.WriteLine("No languages specified. Use -l or --language.");
                return;
            }

            author = string.IsNullOrWhiteSpace(author) ? "Unknown" : author;
            sort = string.IsNullOrWhiteSpace(sort) ? "name" : sort;

            var cwd = Directory.GetCurrentDirectory();
            var outputFullPath = Path.GetFullPath(output);

            var files = Directory.EnumerateFiles(cwd, "*.*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var full = Path.GetFullPath(f);
                    if (string.Equals(full, outputFullPath, StringComparison.OrdinalIgnoreCase))
                        return false;

                    var parts = full.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Any(p => string.Equals(p, "bin", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(p, "obj", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(p, ".git", StringComparison.OrdinalIgnoreCase)))
                        return false;

                    return true;
                });

            var wantAll = langList.Any(l => string.Equals(l, "all", StringComparison.OrdinalIgnoreCase));
            if (!wantAll)
            {
                var wantedExts = langList.Select(l => l.StartsWith('.') ? l : "." + l).ToHashSet(StringComparer.OrdinalIgnoreCase);
                files = files.Where(f => wantedExts.Contains(Path.GetExtension(f)));
            }

            files = sort switch
            {
                "type" => files.OrderBy(f => Path.GetExtension(f)),
                _ => files.OrderBy(f => Path.GetFileName(f))
            };

            var outDir = Path.GetDirectoryName(outputFullPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            int bundledCount = 0;
            using var writer = new StreamWriter(outputFullPath, false, Encoding.UTF8);
            writer.WriteLine("// Author: " + author);

            foreach (var file in files)
            {
                if (note) writer.WriteLine("// Source: " + file);

                string[] lines;
                try
                {
                    lines = File.ReadAllLines(file);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"Warning: could not read '{file}': {ex.Message}");
                    continue;
                }

                if (removeEmptyLines)
                    lines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();

                foreach (var line in lines)
                    writer.WriteLine(line);

                writer.WriteLine();
                bundledCount++;
            }

            Console.WriteLine($"Bundled {bundledCount} files into '{outputFullPath}'.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error bundling files: {ex.Message}");
        }
    }
}
