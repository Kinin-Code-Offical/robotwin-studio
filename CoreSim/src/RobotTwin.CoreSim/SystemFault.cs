using System;
using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [b64-hata-iletileri] What the system's own exceptions mean, said as the app says things: .NET words them in English
    /// whatever the language is, and tells what failed rather than what to do ("The process cannot access the file '…'
    /// because it is being used by another process"). Texts are Turkish, as every text of the engine; the pack holds their English.
    /// </summary>
    public static class SystemFault
    {
        private static readonly Regex Quoted = new Regex("['\"]([^'\"\r\n]+)['\"]", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>What happened and what to do about it; null when the exception's text was written for the user (the app's own, a script's).</summary>
        public static string? Say(Exception ex)
        {
            ex = Cause(ex);
            if (ex is ToldException) return null;
            if (IsProgramFault(ex)) return "Programda beklenmeyen hata: " + Line(ex);
            if (!IsSystems(ex)) return null;
            if (Code(ex) == Fault.Gone) return Unreachable;   // a share that is not there comes as a missing file too
            string file = FileOf(ex);
            string of = file.Length > 0 ? ": " + file : string.Empty;
            switch (ex)
            {
                case FileNotFoundException _:
                    return "Dosya bulunamadı" + of + ". Taşınmış ya da silinmiş olabilir.";
                case DirectoryNotFoundException _:
                case DriveNotFoundException _:
                    return "Klasör bulunamadı" + of + ". Taşınmış ya da silinmiş olabilir.";
                case UnauthorizedAccessException _:
                    return "Erişim izni yok" + of + ". Başka bir klasör seçin ya da dosyanın salt okunur işaretini kaldırın.";
                case BadImageFormatException _:
                    return "Dosya bozuk ya da bu bilgisayara uygun değil.";
                case PathTooLongException _:
                    return "Dosyanın yolu çok uzun. Daha kısa bir klasör seçin.";
                case EndOfStreamException _:
                case InvalidDataException _:
                    return "Dosya bozuk ya da yarım kalmış. Yeniden indirin ya da bir yedeğini açın.";
                case XmlException xml when xml.LineNumber > 0:
                    return "Dosya bozuk, satır " + xml.LineNumber + ". Düzeltin ya da bir yedeğini açın.";
                case JsonException json when json.LineNumber is { } line:
                    // the entry it stopped at too, when it is known ($.Objects[3].Mass): a value of the wrong kind stands in a long line
                    return "Dosya bozuk, satır " + (line + 1) + (json.Path is { Length: > 2 } at && at.StartsWith("$.", StringComparison.Ordinal) ? " (" + at.Substring(2) + ")" : "") +
                           ". Düzeltin ya da bir yedeğini açın.";
                case XmlException _:
                case JsonException _:
                    return "Dosya bozuk ya da yarım kalmış. Yeniden indirin ya da bir yedeğini açın.";
                case OutOfMemoryException _:
                    return "Bellek yetmedi. Açık programları kapatıp yeniden deneyin.";
                case SocketException net:
                    return Network(net);
                case System.Net.Http.HttpRequestException web:
                    return web.InnerException is SocketException inner ? Network(inner) : "Sunucuya ulaşılamadı. İnternet bağlantısına bakın.";
                case TimeoutException _:
                    return "Yanıt gelmedi, süre doldu. Yeniden deneyin.";
                case OperationCanceledException _:
                    return "Durduruldu.";
                case Win32Exception win when win.NativeErrorCode == 1223:
                    return "Durduruldu.";   // the user said no to the elevation prompt
                case Win32Exception win when win.NativeErrorCode == 2 || win.NativeErrorCode == 3:
                    return "Dosya bulunamadı" + of + ". Taşınmış ya da silinmiş olabilir.";
                case Win32Exception win when win.NativeErrorCode == 5:
                    return "Erişim izni yok" + of + ". Başka bir klasör seçin ya da dosyanın salt okunur işaretini kaldırın.";
                case Win32Exception win when win.NativeErrorCode == 1155:
                    return "Bu dosyayı açacak bir program yok.";
                case IOException _:
                case System.Runtime.InteropServices.ExternalException _:   // the shell's: the clipboard, the recycle bin
                    switch (Code(ex))
                    {
                        case Fault.Shared: return "Dosya başka bir programda açık" + of + ". Orada kapatıp yeniden deneyin.";
                        case Fault.Full: return "Disk dolu. Yer açıp yeniden deneyin.";
                        case Fault.Exists: return "Aynı adda bir dosya var" + of + ". Başka bir ad verin.";
                        case Fault.Clipboard: return "Pano başka bir programda açık. Yeniden deneyin.";
                    }

                    break;
            }

            return "Beklenmeyen hata: " + Line(ex);
        }

        /// <summary>The system's own words, for who has to look into it; null when <see cref="Say"/> leaves the exception's text as it is.</summary>
        public static string? Detail(Exception ex)
        {
            if (Say(ex) == null) return null;
            ex = Cause(ex);
            return ex.GetType().FullName + ": " + ex.Message + (ex.InnerException is { } inner ? "\n" + inner.GetType().FullName + ": " + inner.Message : string.Empty);
        }

        /// <summary>What was thrown first: a task's and a reflected call's exception say nothing of their own.</summary>
        private static Exception Cause(Exception ex)
        {
            while (ex.InnerException is { } inner && (ex is TargetInvocationException || ex is TypeInitializationException || ex is AggregateException { InnerExceptions: { Count: 1 } })) ex = inner;
            return ex;
        }

        /// <summary>A fault of the program itself: the runtime words it, wherever it is thrown.</summary>
        private static bool IsProgramFault(Exception ex) =>
            ex is NullReferenceException || ex is IndexOutOfRangeException || ex is InvalidCastException || ex is DivideByZeroException || ex is ArrayTypeMismatchException;

        /// <summary>
        /// Thrown by the framework, not by the app, a plugin or a script: what those say is written for the user. One not thrown
        /// yet has no place; its type then decides, for the types nobody words themselves.
        /// </summary>
        private static bool IsSystems(Exception ex)
        {
            if (ex.Data["english"] != null) return false;   // Told.BadData
            if (ex.TargetSite is not { } site) return false;
            string from = site.Module.Assembly.GetName().Name ?? string.Empty;
            return from == "mscorlib" || from == "netstandard" || from == "System" || from == "WindowsBase" || from.StartsWith("System.", StringComparison.Ordinal)
                || from.StartsWith("Microsoft.Win32", StringComparison.Ordinal) || from.StartsWith("Presentation", StringComparison.Ordinal);
        }

        private const string Unreachable = "Diske ya da ağ klasörüne ulaşılamıyor. Bağlantısına bakıp yeniden deneyin.";

        private enum Fault { Other, Shared, Full, Exists, Gone, Clipboard }

        /// <summary>What an I/O error's number says: Windows' in the HRESULT, Linux' errno as it is.</summary>
        private static Fault Code(Exception ex)
        {
            int hr = ex.HResult;
            if (hr == unchecked((int)0x800401D0)) return Fault.Clipboard;   // CLIPBRD_E_CANT_OPEN
            if ((hr & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000))
                return (hr & 0xFFFF) switch
                {
                    32 => Fault.Shared,    // sharing violation
                    33 => Fault.Shared,    // lock violation
                    39 => Fault.Full,      // handle disk full
                    112 => Fault.Full,     // disk full
                    80 => Fault.Exists,    // file exists
                    183 => Fault.Exists,   // already exists
                    21 => Fault.Gone,      // not ready
                    53 => Fault.Gone,      // network path not found
                    55 => Fault.Gone,      // network resource gone
                    59 => Fault.Gone,      // unexpected network error
                    64 => Fault.Gone,      // network name gone
                    67 => Fault.Gone,      // network name not found
                    1167 => Fault.Gone,    // device not connected
                    _ => Fault.Other
                };
            return hr switch
            {
                11 => Fault.Shared,        // EAGAIN: another process holds the lock
                16 => Fault.Shared,        // EBUSY
                26 => Fault.Shared,        // ETXTBSY
                28 => Fault.Full,          // ENOSPC
                122 => Fault.Full,         // EDQUOT
                17 => Fault.Exists,        // EEXIST
                107 => Fault.Gone,         // ENOTCONN
                116 => Fault.Gone,         // ESTALE
                _ => Fault.Other
            };
        }

        private static string Network(SocketException ex)
        {
            switch (ex.SocketErrorCode)
            {
                case SocketError.AddressAlreadyInUse: return "Bağlantı noktası kullanımda. Başka bir numara verin ya da öteki programı kapatın.";
                case SocketError.AccessDenied: return "Bağlantı noktasına izin yok. Başka bir numara verin.";
                case SocketError.ConnectionRefused: return "Karşı taraf bağlantıyı kabul etmedi. Çalıştığına ve numarasına bakın.";
                case SocketError.HostNotFound:
                case SocketError.NoData: return "Sunucu bulunamadı. Adresine ve internet bağlantısına bakın.";
                case SocketError.TimedOut: return "Yanıt gelmedi, süre doldu. Yeniden deneyin.";
                default: return "Bağlantı koptu. Yeniden deneyin.";
            }
        }

        /// <summary>The file or folder it is about, by its name alone; empty when it does not say.</summary>
        private static string FileOf(Exception ex)
        {
            string path = ex is FileNotFoundException { FileName: { Length: > 0 } named } ? named : string.Empty;
            if (path.Length == 0 && Quoted.Match(ex.Message) is { Success: true } m) path = m.Groups[1].Value;
            int cut = path.TrimEnd('\\', '/').LastIndexOfAny(new[] { '\\', '/' });
            string name = (cut >= 0 ? path.Substring(cut + 1) : path).TrimEnd('\\', '/');
            int comma = name.IndexOf(", Version=", StringComparison.Ordinal);   // an assembly's full name
            return comma > 0 ? name.Substring(0, comma) : name;
        }

        /// <summary>The system's words in one line.</summary>
        private static string Line(Exception ex) => ex.Message.Replace("\r", string.Empty).Replace('\n', ' ').Trim();
    }
}
