using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

const string metadataPath = "packaging/flatpak/io.github.freakdaniel.Pookie.metainfo.xml";
var version = XDocument.Load("Directory.Build.props").Root!
    .Elements("PropertyGroup").Elements("VersionPrefix").Single().Value.Trim();
if (!Regex.IsMatch(version, @"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z"))
    throw new InvalidDataException("Set VersionPrefix to a numeric major.minor.patch version.");

var package = JsonNode.Parse(File.ReadAllText("package.json"))!.AsObject();
var lockfile = JsonNode.Parse(File.ReadAllText("package-lock.json"))!.AsObject();
var rootPackage = lockfile["packages"]![""]!.AsObject();
var metadata = XDocument.Load(metadataPath);
var releases = metadata.Root?.Element("releases")
    ?? throw new InvalidDataException($"Missing releases in {metadataPath}.");

if ((string?)package["version"] != version)
{
    package["version"] = version;
    SaveJson("package.json", package);
}
if ((string?)lockfile["version"] != version || (string?)rootPackage["version"] != version)
{
    lockfile["version"] = version;
    rootPackage["version"] = version;
    SaveJson("package-lock.json", lockfile);
}

if ((string?)releases.Element("release")?.Attribute("version") != version)
{
    var release = releases.Elements("release").FirstOrDefault(r => (string?)r.Attribute("version") == version);
    release?.Remove();
    releases.AddFirst(release ?? new XElement("release", new XAttribute("version", version),
        new XAttribute("date", DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));
    File.WriteAllText(metadataPath, $"{metadata.Declaration}\n{metadata}\n".ReplaceLineEndings("\n"));
}

Console.WriteLine($"Pookie version {version}");

static void SaveJson(string path, JsonObject document)
{
    var options = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    File.WriteAllText(path, document.ToJsonString(options).ReplaceLineEndings("\n") + "\n");
}
