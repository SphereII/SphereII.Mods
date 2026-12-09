using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace GameVersionReader
{
    // Stamps the topmost "Version:" changelog entry in a ReadMe.md with the
    // 7 Days To Die version it was built against, read out of Assembly-CSharp.dll, and with
    // --mod-version, the mod version just built (see StampModVersion).
    // Invoked from the 0-SCore post-build event; never fails the build.
    internal static class Program
    {
        private const string DefaultGameInstallPath = @"C:\Program Files (x86)\Steam\steamapps\common\7 Days To Die";

        // Matches a line this tool stamped: the version as GetGameVersion formats it, then anything
        // appended by hand. An unrecognized line is overwritten outright, as before.
        private static readonly Regex StampedVersionPattern = new Regex(
            @"^\s*Game Version:\s*(?:v|Alpha)\d+(?:\.\d+)*(?:\s*\(b\d+\))?(?<suffix>.*?)\s*$");

        private static int Main(string[] args)
        {
            // --mod-version=<x> is a switch rather than a position, so the optional game install
            // path keeps its place.
            string modVersion = null;
            var positional = new System.Collections.Generic.List<string>();
            foreach (var arg in args)
            {
                if (arg.StartsWith(ModVersionSwitch, StringComparison.OrdinalIgnoreCase))
                    modVersion = arg.Substring(ModVersionSwitch.Length).Trim();
                else
                    positional.Add(arg);
            }

            if (positional.Count < 1)
            {
                Console.Error.WriteLine("Usage: GameVersionReader <ReadMe.md path> [game install path] [--mod-version=<version>]");
                return 0;
            }

            string readmePath = positional[0];
            string gameInstallPath = positional.Count > 1 && !string.IsNullOrWhiteSpace(positional[1])
                ? positional[1]
                : DefaultGameInstallPath;

            if (!string.IsNullOrEmpty(modVersion))
                StampModVersion(readmePath, modVersion);

            string dllPath = Path.Combine(gameInstallPath, "7DaysToDie_Data", "Managed", "Assembly-CSharp.dll");

            string version = GetGameVersion(dllPath);
            if (version == null)
            {
                Console.Error.WriteLine($"GameVersionReader: could not determine game version from '{dllPath}'; ReadMe.md left untouched.");
                return 0;
            }

            StampReadme(readmePath, version);
            return 0;
        }

        private const string ModVersionSwitch = "--mod-version=";

        private static readonly Regex VersionLinePattern = new Regex(@"^Version:\s*(?<version>\S+)\s*$");

        // Labels the topmost "Version:" changelog entry with the mod version just built.
        // An entry whose version is already a git tag has been released: it is left as it is, and a
        // new entry is started above it for the changes that follow. Any other entry is still being
        // written, so it takes the new number.
        private static void StampModVersion(string readmePath, string modVersion)
        {
            if (!File.Exists(readmePath))
                return;

            string text = File.ReadAllText(readmePath).Replace("\r\n", "\n");
            var lines = text.Split('\n').ToList();

            int versionIndex = lines.FindIndex(l => l.TrimStart().StartsWith("Version:"));
            if (versionIndex < 0)
                return;

            var match = VersionLinePattern.Match(lines[versionIndex].Trim());
            string current = match.Success ? match.Groups["version"].Value : "";
            if (current == modVersion)
                return;

            string versionLine = "Version: " + modVersion;
            if (current != "" && IsReleased(readmePath, current))
                lines.InsertRange(versionIndex, new[] { versionLine, "" });
            else
                lines[versionIndex] = versionLine;

            File.WriteAllText(readmePath, string.Join("\n", lines), new UTF8Encoding(true));
        }

        // True when a git tag of that name exists in the ReadMe's repository. If git can't be asked,
        // the entry is treated as unreleased: relabelling it is recoverable, while starting a new
        // entry on every build would not be.
        private static bool IsReleased(string readmePath, string version)
        {
            try
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo("git", $"tag --list \"{version}\"")
                {
                    WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(readmePath)),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using var process = System.Diagnostics.Process.Start(startInfo);
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(10000);
                return process.ExitCode == 0 && output.Trim() == version;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"GameVersionReader: could not ask git whether {version} is released: {ex.Message}");
                return false;
            }
        }

        private static string GetGameVersion(string strFolder)
        {
            if (!File.Exists(strFolder))
                return null;

            try
            {
                using var module = ModuleDefinition.ReadModule(strFolder, new ReaderParameters { ReadWrite = false });
                var constants = module.Types.First(d => d.Name == "Constants");
                var major = constants.Fields.SingleOrDefault(c => c.Name == "cVersionMajor");
                var minor = constants.Fields.SingleOrDefault(c => c.Name == "cVersionMinor");
                var build = constants.Fields.SingleOrDefault(c => c.Name == "cVersionBuild");
                if (major == null || minor == null)
                    return null;

                if (!int.TryParse(major.Constant.ToString(), out int convertedMajor))
                    return null;
                if (!int.TryParse(minor.Constant.ToString(), out int convertedMinor))
                    return null;

                // cVersionMinor packs two digits, e.g. 10 means ".1.0".
                string minorVersion = $"{convertedMinor / 10}.{convertedMinor % 10}";

                // It's doubtful that we'll ever see a stable release above a version of 10. Right?
                string version = convertedMajor > 10
                    ? "Alpha" + convertedMajor + "." + minorVersion
                    : "v" + convertedMajor + "." + minorVersion;

                if (build != null && int.TryParse(build.Constant.ToString(), out int convertedBuild))
                    version += $" (b{convertedBuild})";

                return version;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"GameVersionReader: failed to read '{strFolder}': {ex.Message}");
                return null;
            }
        }

        private static void StampReadme(string readmePath, string gameVersion)
        {
            if (!File.Exists(readmePath))
                return;

            // Normalize to LF for the split/join round-trip; the file is LF-only and
            // rewriting with Environment.NewLine would touch every line and blow up the diff.
            string text = File.ReadAllText(readmePath).Replace("\r\n", "\n");
            var lines = text.Split('\n').ToList();

            int versionIndex = lines.FindIndex(l => l.TrimStart().StartsWith("Version:"));
            if (versionIndex < 0)
                return;

            int nextIndex = versionIndex + 1;
            string stampedLine = "\tGame Version: " + gameVersion;
            if (nextIndex < lines.Count && lines[nextIndex].TrimStart().StartsWith("Game Version:"))
            {
                // Keep any hand-written tag after the version, e.g. "(latest_experimental)", so a
                // rebuild refreshes the version without discarding the note.
                var match = StampedVersionPattern.Match(lines[nextIndex]);
                if (match.Success)
                    stampedLine += match.Groups["suffix"].Value;

                if (lines[nextIndex] == stampedLine)
                    return; // already up to date

                lines[nextIndex] = stampedLine; // game was rebuilt against a different version - update in place
                File.WriteAllText(readmePath, string.Join("\n", lines), new UTF8Encoding(true));
                return;
            }

            lines.Insert(nextIndex, stampedLine);

            File.WriteAllText(readmePath, string.Join("\n", lines), new UTF8Encoding(true));
        }
    }
}