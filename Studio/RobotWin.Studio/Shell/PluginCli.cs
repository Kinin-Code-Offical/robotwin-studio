using System;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Sdk;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [plugin-security] The plugin publisher's command line, windowless. Each writes what it did to --out (default
    /// plugin-cli.txt in the temp folder), as the app has no console:
    /// <list type="bullet">
    /// <item><c>--plugin-keygen &lt;key.json&gt;</c>: a new ES256 key; the private file and its public half (key.pub.json).</item>
    /// <item><c>--plugin-sign &lt;folder&gt; --key &lt;key.json&gt; --publisher &lt;name&gt;</c>: signature.json over every file of the folder.</item>
    /// <item><c>--plugin-check &lt;folder&gt;</c>: the manifest, the permissions it names and the ones its code uses, its signature,
    /// and what the app would do with it.</item>
    /// </list>
    /// </summary>
    internal static class PluginCli
    {
        public static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            string? Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }

            string? keygen = Arg("--plugin-keygen"), sign = Arg("--plugin-sign"), check = Arg("--plugin-check");
            if (keygen == null && sign == null && check == null) return false;
            var log = new StringBuilder();
            try
            {
                if (keygen != null)
                {
                    if (File.Exists(keygen)) throw new IOException($"{keygen} zaten var; üzerine yazılmaz.");
                    var key = PluginSigningKey.Generate();
                    File.WriteAllText(keygen, key.ToJson(includePrivate: true));
                    string pub = Path.ChangeExtension(keygen, null) + ".pub.json";
                    File.WriteAllText(pub, key.ToJson(includePrivate: false));
                    log.AppendLine("Anahtar: " + keygen + " (özel, kimseyle paylaşmayın)");
                    log.AppendLine("Açık yarısı: " + pub);
                    log.AppendLine("Açık anahtar: " + key.PublicKey);
                    log.AppendLine("Parmak izi: " + key.Fingerprint);
                }
                else if (sign != null)
                {
                    string keyFile = Arg("--key") ?? throw new ArgumentException("--key <anahtar.json> gerekli.");
                    string publisher = Arg("--publisher") ?? throw new ArgumentException("--publisher <ad> gerekli.");
                    var key = PluginSigningKey.FromJson(File.ReadAllText(keyFile));
                    PluginSignature.Sign(sign, key, publisher);
                    var m = PluginManifest.Read(Path.Combine(sign, PluginManifest.FileName));
                    var v = PluginSignature.Verify(sign, m);
                    log.AppendLine($"İmzalandı: {m.Id} {m.Version}, {PluginSignature.Hashes(sign).Count} dosya, yayıncı {publisher} ({key.Fingerprint}); doğrulama: {v.State}");
                }
                else
                {
                    var m = PluginManifest.Read(Path.Combine(check!, PluginManifest.FileName));
                    var problems = m.Validate();
                    var d = PluginPolicy.Decide(m, PluginTrust.Load(PluginTrust.DefaultPath));
                    log.AppendLine($"Eklenti: {m.Id} {m.Version} ({m.Name}), SDK {m.SdkVersion}.{m.SdkMinor}");
                    foreach (var p in problems) log.AppendLine("Sorun: " + p);
                    log.AppendLine("Bildirdiği izinler: " + (m.Permissions.Count == 0 ? "yok" : string.Join(", ", m.Permissions)));
                    log.AppendLine("Kodunun kullandıkları: " + (d.Inspection.Required.Count == 0 ? "yok" : string.Join(", ", d.Inspection.Required.Select(r => r + " (" + d.Inspection.Evidence[r] + ")"))));
                    if (d.Inspection.Error != null) log.AppendLine("İnceleme: " + d.Inspection.Error);
                    log.AppendLine("İmza: " + d.Signature.State + (d.Signature.State == PluginSignatureState.None ? "" : $" — {d.Signature.Publisher} ({d.Signature.Fingerprint}){(d.Signature.Problem != null ? ": " + d.Signature.Problem : "")}"));
                    log.AppendLine("İçerik özeti: " + d.ContentHash);
                    log.AppendLine("Karar: " + d.Verdict + " — " + d.Reason);
                    exitCode = problems.Count > 0 || d.Verdict == PluginVerdict.Refuse ? 2 : 0;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException || ex is FormatException ||
                                       ex is System.Text.Json.JsonException || ex is InvalidOperationException || ex is System.Security.Cryptography.CryptographicException)
            {
                log.AppendLine("Hata: " + ex.Message);
                exitCode = 1;
            }

            string outPath = Arg("--out") ?? Path.Combine(Path.GetTempPath(), "plugin-cli.txt");
            File.WriteAllText(outPath, log.ToString(), new UTF8Encoding(false));
            return true;
        }
    }
}
