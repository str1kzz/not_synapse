using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace BarracudaOverlay
{
    internal static class BasiliskLocalLaunch
    {
        internal const string WithArgs="appArgs",Document="document",Folder="folder",Website="website";
        internal const int MaxArgs=512,MaxUrl=2048;
        internal const string Documents="*.txt;*.pdf;*.docx;*.xlsx;*.pptx;*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.mp3;*.wav;*.mp4";
        private static readonly string[] Extensions=Documents.Replace("*","").Split(';');

        internal static bool Supports(string kind)
        {
            return kind==WithArgs || kind==Document || kind==Folder || kind==Website;
        }

        // Use a distinct binding kind. An old "app" value is always interpreted as the
        // full executable path and can never acquire arguments while loading a profile.
        internal static string Pack(string path,string arguments)
        {
            string value=path+"\n"+arguments;
            Parse(WithArgs,value);
            return value;
        }

        private static bool Plain(string text)
        {
            return !String.IsNullOrWhiteSpace(text) && text.Trim()==text &&
                !text.Any(c=>Char.IsControl(c) || c=='\u2028' || c=='\u2029' ||
                    Char.GetUnicodeCategory(c)==UnicodeCategory.Format);
        }

        private static string[] Parse(string kind,string value)
        {
            if (!Supports(kind) || String.IsNullOrEmpty(value) || value.Length>8192)
                throw new ArgumentException("Выберите, что открыть.");
            if (kind==Website)
            {
                Uri uri;
                if (value.Length>MaxUrl || !Plain(value) || value.IndexOfAny(new[]{'\\','"'})>=0 ||
                    !Uri.TryCreate(value,UriKind.Absolute,out uri) || !uri.IsWellFormedOriginalString() ||
                    (uri.Scheme!=Uri.UriSchemeHttp && uri.Scheme!=Uri.UriSchemeHttps) ||
                    uri.Host.Length==0 || uri.UserInfo.Length!=0 || !Plain(Uri.UnescapeDataString(value)))
                    throw new ArgumentException("Введите полный адрес http:// или https:// без логина и пароля.");
                return new[]{uri.AbsoluteUri};
            }
            var parts=value.Split('\n');
            if (kind==WithArgs)
            {
                if (parts.Length!=2 || !Plain(parts[1]) || parts[1].Length>MaxArgs ||
                    parts[1].IndexOfAny("&|<>^%;'$@".ToCharArray())>=0 || parts[1].Count(c=>c=='"')%2!=0 ||
                    Regex.IsMatch(parts[1],@"\.(bat|cmd|ps1|psm1|js|jse|vbs|vbe|wsf|hta|sh|py|pyw|pl|rb|ahk|lnk|url|exe|com|dll|msi)\b",
                        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                    throw new ArgumentException("Укажите до 512 символов в одну строку без скриптов и команд оболочки.");
            }
            else if (parts.Length!=1) throw new ArgumentException("Проверьте путь к файлу или папке.");
            string path=parts[0];
            if (!Plain(path) || path.Length<3 || path.Length>1024 || path[1]!=':' || path[2]!='\\' ||
                !((path[0]>='A' && path[0]<='Z') || (path[0]>='a' && path[0]<='z')) ||
                (path.Length>3 && path.Substring(3).Split('\\').Any(s=>s.Length==0 || s.EndsWith(".") ||
                    s.EndsWith(" ") || s.IndexOfAny(Path.GetInvalidFileNameChars())>=0)))
                throw new ArgumentException("Выберите полный локальный путь без сетевых папок и ссылок.");
            if (kind==Document && !Extensions.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Выберите документ, изображение, аудио или видео из списка форматов.");
            if (kind==WithArgs && (!BasiliskProfile.ValidApplication(path) || Blocked(path)))
                throw new ArgumentException("Аргументы доступны только для приложений с окном, без интерпретаторов.");
            return parts;
        }

        internal static bool ValidStored(string kind,string value)
        {
            try { Parse(kind,value); return true; }
            catch (ArgumentException) { return false; }
        }

        private static bool Blocked(string name)
        {
            if (String.IsNullOrEmpty(name)) return false;
            return Regex.IsMatch(Path.GetFileName(name),
                @"^(cmd|command|powershell.*|pwsh|wscript|cscript|mshta|rundll32|regsvr32|regedit|msiexec|msbuild|installutil|explorer|control|conhost|wt|windowsterminal|wsl|bash|sh|zsh|mintty|python.*|pyw?|ruby.*|perl.*|php.*|node.*|javaw?|jshell|lua.*|deno|bun|autoit.*|autohotkey.*|wish.*|tclsh.*|dotnet|mmc|hh)(\.exe)?(\.mui)?$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }

        private static void CheckApplication(string path)
        {
            // Console programs and script hosts are not argument targets. Check the
            // original binary name as well as the current filename before each launch.
            using (var file=new BinaryReader(File.OpenRead(path)))
            {
                if (file.BaseStream.Length<64 || file.ReadUInt16()!=0x5a4d) throw new InvalidDataException();
                file.BaseStream.Position=60;
                int pe=file.ReadInt32();
                if (pe<64 || pe>file.BaseStream.Length-94) throw new InvalidDataException();
                file.BaseStream.Position=pe;
                if (file.ReadUInt32()!=0x4550) throw new InvalidDataException();
                file.BaseStream.Position=pe+92L;
                if (file.ReadUInt16()!=2) throw new InvalidDataException();
            }
            var info=FileVersionInfo.GetVersionInfo(path);
            if (Blocked(info.OriginalFilename) || Blocked(info.InternalName)) throw new InvalidDataException();
        }

        internal static ProcessStartInfo Prepare(string kind,string value)
        {
            var parts=Parse(kind,value);
            string target=parts[0];
            if (kind==WithArgs)
            {
                var app=BasiliskLocalActions.ProgramStart("app",target);
                try { CheckApplication(target); }
                catch (Exception ex) { throw new ArgumentException("Параметры недоступны для этой программы.",ex); }
                app.Arguments=parts[1];
                return app;
            }
            if (kind!=Website)
                BasiliskLocalActions.CheckLocalPath(target,kind==Folder,"Выберите доступный локальный файл или папку без ссылок.");
            if (kind==Document)
            {
                using (var file=File.Open(target,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                    if (file.ReadByte()=='M' && file.ReadByte()=='Z')
                        throw new ArgumentException("Исполняемый файл нельзя открыть как документ.");
            }
            // Ask Windows for the default open association. Never build a shell command.
            return new ProcessStartInfo(target) {UseShellExecute=true,Verb="open"};
        }
    }
}
