using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CoursePilot
{
    internal sealed class PythonEnvironmentResult
    {
        public string Executable, Version, Description, Dependencies;
        public bool CanLaunch, Usable, VerifiedDependencies;
        internal int MissingPackages, VersionMismatches;
    }

    internal static class PythonEnvironments
    {
        private sealed class Package
        {
            internal string Name, Import, Constraint;
        }
        private sealed class Needs
        {
            internal readonly List<Package> Packages = new List<Package>();
            internal readonly List<string> Unknown = new List<string>();
            internal string Python;
        }
        private sealed class Candidate
        {
            internal string Path, Label;
        }
        private static readonly Dictionary<string,string> Imports = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            {"flask", "flask"}, {"flask-sqlalchemy", "flask_sqlalchemy"}, {"sqlalchemy", "sqlalchemy"},
            {"waitress", "waitress"}, {"requests", "requests"}, {"jinja2", "jinja2"}, {"pillow", "PIL"},
            {"beautifulsoup4", "bs4"}, {"pyyaml", "yaml"}, {"django", "django"}, {"werkzeug", "werkzeug"},
            {"numpy", "numpy"}, {"pandas", "pandas"}, {"flask-login", "flask_login"}
        };

        // A probe is fresh for every resolution. pip/venv changes need no cache invalidation.
        public static void ClearCache() { }

        private static string ReadSmall(string path, int limit)
        {
            if (!File.Exists(path)) return "";
            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                char[] chars = new char[limit];
                return new string(chars, 0, reader.ReadBlock(chars, 0, chars.Length));
            }
        }

        private static string Normalize(string name) { return Regex.Replace(name.ToLowerInvariant(), @"[-_.]+", "-"); }

        private static Needs Requirements(string root, string entryRelative)
        {
            var needs = new Needs();
            if (String.IsNullOrEmpty(root) || !Directory.Exists(root)) return needs;
            string reqPath = Path.Combine(root, "requirements.txt");
            string req = ReadSmall(reqPath, 65536);
            if (req.Length == 65536) needs.Unknown.Add("依赖文件过长，仅检查前 64 Ki 个字符");
            foreach (string raw in req.Split('\n'))
            {
                string line = Regex.Replace(raw.Trim(), @"(^|\s)#.*$", "").Trim();
                if (line.Length == 0) continue;
                var m = Regex.Match(line, @"^([A-Za-z0-9][A-Za-z0-9._-]*)(\s*(?:(?:==|!=|<=|>=|<|>|~=)\s*[0-9A-Za-z.*+!_-]+\s*(?:,\s*(?:==|!=|<=|>=|<|>|~=)\s*[0-9A-Za-z.*+!_-]+\s*)*)?)$");
                if (!m.Success || needs.Packages.Count >= 120)
                {
                    if (!needs.Unknown.Contains("含条件、扩展项、引用或其他未识别的依赖声明"))
                        needs.Unknown.Add("含条件、扩展项、引用或其他未识别的依赖声明");
                    continue;
                }
                string name = Normalize(m.Groups[1].Value);
                string module; Imports.TryGetValue(name, out module);
                needs.Packages.Add(new Package { Name = name, Import = module, Constraint = Regex.Replace(m.Groups[2].Value, @"\s+", "") });
            }
            if (needs.Packages.Count == 0)
            {
                var entries = new List<string> { "app.py", "run.py", "main.py" };
                if (!String.IsNullOrEmpty(entryRelative) && !Path.IsPathRooted(entryRelative) &&
                    entryRelative.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
                {
                    string full = Path.GetFullPath(Path.Combine(root, entryRelative));
                    string prefix = Path.GetFullPath(root).TrimEnd('\\','/') + Path.DirectorySeparatorChar;
                    if (full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                    {
                        // ProjectFiles also rejects private names and reparse points. Keep this check independent
                        // of size limits on editable files and avoid following a link passed directly to Resolve.
                        bool linked = false;
                        for (string p = full; p != null && p.Length >= prefix.Length; p = Path.GetDirectoryName(p))
                            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) { linked = true; break; }
                        if (!linked && !entries.Contains(entryRelative,StringComparer.OrdinalIgnoreCase)) entries.Add(entryRelative);
                    }
                }
                foreach (string entry in entries)
                {
                    string script = ReadSmall(Path.Combine(root,entry), 65536);
                    foreach (Match import in Regex.Matches(script, @"(?m)^[ \t]*(?:from[ \t]+([\w.]+)[ \t]+import\b|import[ \t]+([^#;\r\n]+))"))
                    {
                        foreach (string part in (import.Groups[1].Success ? import.Groups[1].Value : import.Groups[2].Value).Split(','))
                        {
                            string module = Regex.Match(part.Trim(), @"^[A-Za-z_]\w*").Value;
                            foreach (var known in Imports)
                                if (known.Value == module && !needs.Packages.Any(p => p.Name == known.Key))
                                    needs.Packages.Add(new Package { Name = known.Key, Import = module, Constraint = "" });
                        }
                    }
                }
            }
            string version = ReadSmall(Path.Combine(root,".python-version"), 256).Trim();
            if (version.Length > 0)
            {
                if (Regex.IsMatch(version, @"^\d+\.\d+(?:\.\d+)?$"))
                    needs.Python = "==" + version + (version.Split('.').Length == 2 ? ".*" : "");
                else needs.Unknown.Add(".python-version 使用了未识别的版本名");
            }
            string toml = ReadSmall(Path.Combine(root, "pyproject.toml"), 65536);
            var section = Regex.Match(toml, @"(?ms)^\[project\][^\S\n]*\n(.*?)(?=^\[|\z)");
            var python = Regex.Match(section.Groups[1].Value, "(?m)^\\s*requires-python\\s*=\\s*['\"]([^'\"\\r\\n]+)['\"]");
            if (python.Success)
                needs.Python = (needs.Python == null ? "" : needs.Python + ",") + Regex.Replace(python.Groups[1].Value, @"\s+", "");
            return needs;
        }

        private static int[] Numbers(string version)
        {
            if (!Regex.IsMatch(version, @"^\d{1,8}(?:\.\d{1,8}){0,10}$")) return null;
            return version.Split('.').Select(Int32.Parse).ToArray();
        }

        private static bool? MatchVersion(string version, string limits)
        {
            if (String.IsNullOrEmpty(limits)) return true;
            int[] installed = Numbers(version);
            bool unknown = false;
            foreach (string requirement in limits.Split(','))
            {
                Match m = Regex.Match(requirement, @"^(==|!=|<=|>=|<|>|~=)([0-9].*)$");
                if (!m.Success) { unknown = true; continue; }
                string op = m.Groups[1].Value, target = m.Groups[2].Value;
                bool prefix = target.EndsWith(".*", StringComparison.Ordinal);
                int[] wanted = Numbers(prefix ? target.Substring(0, target.Length - 2) : target);
                if (wanted == null || installed == null)
                {
                    if (String.Equals(target, version, StringComparison.OrdinalIgnoreCase) && op == "==") continue;
                    unknown = true; continue;
                }
                int cmp = 0;
                for (int i = 0; i < (prefix ? wanted.Length : Math.Max(installed.Length, wanted.Length)); i++)
                {
                    cmp = (i < installed.Length ? installed[i] : 0).CompareTo(i < wanted.Length ? wanted[i] : 0);
                    if (cmp != 0) break;
                }
                if (prefix && op != "==" && op != "!=") { unknown = true; continue; }
                if (op == "~=" && wanted.Length < 2) { unknown = true; continue; }
                if (op == "==" && cmp != 0 || op == "!=" && cmp == 0 || op == "<" && cmp >= 0 || op == ">" && cmp <= 0 ||
                    op == "<=" && cmp > 0 || op == ">=" && cmp < 0 || op == "~=" && (cmp < 0 || !wanted.Take(wanted.Length-1).SequenceEqual(installed.Concat(new int[wanted.Length]).Take(wanted.Length-1))))
                    return false;
            }
            return unknown ? (bool?)null : true;
        }

        // Inspect distribution metadata and module files without importing third-party or project code.
        // -I -S omits the project directory, Python environment overrides and normal site startup hooks.
        private const string Inspection = @"import json, os, sys
from importlib.machinery import PathFinder
import site
def inspect_course(wanted):
    exe_dir = os.path.dirname(sys.executable)
    env = os.path.dirname(exe_dir) if os.path.basename(exe_dir).lower() == 'scripts' else exe_dir
    cfg = os.path.join(env, 'pyvenv.cfg')
    paths = [os.path.join(env, 'Lib', 'site-packages')]
    if os.path.isfile(cfg):
        with open(cfg, encoding='utf-8-sig', errors='replace') as f:
            include_base = any(line.lower().replace(' ', '').strip() == 'include-system-site-packages=true' for line in f)
    else:
        include_base = not any(n.lower().endswith('._pth') for n in os.listdir(exe_dir))
    if include_base:
        user_site = site.getusersitepackages()
        if not os.path.isfile(cfg):
            paths.insert(0,user_site)
        else:
            paths.append(user_site)
        paths.append(os.path.join(sys.base_prefix,'Lib','site-packages'))
    found = {}
    names = set(pair[0] for pair in wanted)
    for folder in paths:
        if not names or not os.path.isdir(folder): continue
        for fn in os.listdir(folder):
            if not fn.lower().endswith(('.dist-info','.egg-info')): continue
            base = fn.rsplit('.',1)[0]
            name = base.split('-',1)[0].lower().replace('_','-').replace('.','-')
            if name not in names or name in found: continue
            meta = os.path.join(folder,fn)
            if os.path.isdir(meta): meta = os.path.join(meta,'METADATA' if fn.lower().endswith('.dist-info') else 'PKG-INFO')
            if not os.path.isfile(meta): continue
            with open(meta, encoding='utf-8', errors='replace') as f:
                for ln in f.read(32768).splitlines():
                    if ln.startswith('Version:'):
                        found[name] = ln[8:].strip(); break
    result = {}
    for name, module in wanted:
        seen = PathFinder.find_spec(module, paths) is not None if module else None
        result[name] = [found.get(name), seen]
    print(json.dumps({'python':list(sys.version_info[:3]),'packages':result},ensure_ascii=True))
";

        private static string VenvProblem(string executable, bool projectVenv)
        {
            string dir = Path.GetDirectoryName(executable);
            bool scripts = String.Equals(Path.GetFileName(dir), "Scripts", StringComparison.OrdinalIgnoreCase);
            string cfg = scripts ? Path.Combine(Path.GetDirectoryName(dir), "pyvenv.cfg") : "";
            if (!File.Exists(cfg)) return projectVenv ? "缺少 pyvenv.cfg" : null;
            var home = Regex.Match(ReadSmall(cfg, 8192), @"(?mi)^\s*home\s*=\s*(.+)$");
            if (home.Success)
            {
                string baseDir = home.Groups[1].Value.Trim().Trim('"');
                if (!Path.IsPathRooted(baseDir) || !File.Exists(Path.Combine(baseDir, "python.exe")))
                    return "虚拟环境记录的基础 Python 已不存在，可能来自另一台电脑";
            }
            return null;
        }

        private static PythonEnvironmentResult Inspect(Candidate candidate, Needs needs, string workingDir)
        {
            var result = new PythonEnvironmentResult { Executable = candidate.Path, Description = candidate.Label, Dependencies = "" };
            if (!File.Exists(candidate.Path)) { result.Dependencies = "找不到解释器文件"; return result; }
            string venv = VenvProblem(candidate.Path, candidate.Label.StartsWith("项目环境"));
            if (venv != null) { result.Dependencies = venv; return result; }
            var format = new JavaScriptSerializer();
            string inline = Inspection + "\nwith open('packages.json',encoding='utf-8') as f: inspect_course(json.load(f))\n";
            string encoded = Convert.ToBase64String(Encoding.ASCII.GetBytes(inline));
            var info = new ProcessStartInfo(candidate.Path, "-I -S -B -c \"import base64;exec(base64.b64decode('" + encoded + "'))\"")
            { WorkingDirectory = workingDir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            info.EnvironmentVariables.Clear();
            foreach (string name in new[] { "SystemRoot", "WINDIR", "SystemDrive", "PATH", "APPDATA", "LOCALAPPDATA",
                "USERPROFILE", "TEMP", "TMP", "HOMEDRIVE", "HOMEPATH", "ProgramData", "ProgramFiles", "ProgramFiles(x86)" })
            {
                string value = Environment.GetEnvironmentVariable(name);
                if (!String.IsNullOrEmpty(value)) info.EnvironmentVariables[name] = value;
            }
            var reply = new StringBuilder();
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { if (e.Data != null && reply.Length + e.Data.Length < 131072) reply.Append(e.Data); };
                process.ErrorDataReceived += delegate { };
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine();
                if (!process.WaitForExit(2300))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    result.Dependencies = "解释器启动检查超时"; return result;
                }
                process.WaitForExit();
                if (process.ExitCode != 0 || reply.Length == 0) { result.Dependencies = "无法用此解释器完成 Python 3 启动检查"; return result; }
            }
            var data = (Dictionary<string,object>)format.DeserializeObject(reply.ToString());
            result.Version = String.Join(".",((object[])data["python"]).Select(x=>x.ToString()).ToArray());
            if (!result.Version.StartsWith("3.")) { result.Dependencies = "需要 Python 3"; return result; }
            result.CanLaunch = true;
            var missing = new List<string>();
            var unknown = new List<string>(needs.Unknown);
            bool? pythonOk = MatchVersion(result.Version, needs.Python);
            if (pythonOk == false)
            {
                result.VersionMismatches++;
                missing.Add("项目要求 Python " + needs.Python + "，当前 " + result.Version);
            }
            if (pythonOk == null) unknown.Add("Python " + needs.Python + " 尚待核对");
            var observed = (Dictionary<string,object>)data["packages"];
            var matched = new List<string>();
            foreach (Package p in needs.Packages)
            {
                var package = (object[])observed[p.Name];
                string version = package[0] as string;
                if (Object.Equals(package[1],false) || version == null && package[1] == null)
                {
                    result.MissingPackages++;
                    missing.Add("缺少 " + p.Name + p.Constraint);
                }
                else if (version == null && p.Constraint != "") unknown.Add(p.Name + " 可见，版本未知");
                else
                {
                    bool? ok = MatchVersion(version ?? "", p.Constraint);
                    if (ok == false)
                    {
                        result.VersionMismatches++;
                        missing.Add(p.Name + " 已装 " + version + "，要求 " + p.Constraint);
                    }
                    else if (ok == null) unknown.Add(p.Name + " " + version + "，需核对 " + p.Constraint);
                    else matched.Add(p.Name + (version == null ? "" : " " + version));
                }
            }
            result.Usable = missing.Count == 0;
            result.VerifiedDependencies = result.Usable && unknown.Count == 0;
            result.Dependencies = String.Join("；", missing.Concat(unknown).Take(6).ToArray());
            if (result.Dependencies.Length == 0) result.Dependencies = matched.Count == 0 ? "未发现需要核对的第三方依赖" :
                "已核对 " + String.Join("、", matched.Distinct().Take(8).ToArray());
            return result;
        }

        private static void Add(List<Candidate> options, string path, string label)
        {
            if (String.IsNullOrEmpty(path) || options.Any(o=>String.Equals(o.Path,path,StringComparison.OrdinalIgnoreCase))) return;
            options.Add(new Candidate { Path=path, Label=label });
        }
        private static List<Candidate> Candidates(string root,string place)
        {
            var options = new List<Candidate>();
            string bundled = PythonSession.FindBundledInterpreter();
            if (place != "dorm") Add(options,bundled,"随软件附带");
            if (!String.IsNullOrEmpty(root))
                foreach (string name in new[]{".venv","venv","env"})
                {
                    string dir = Path.Combine(root,name);
                    if (File.Exists(Path.Combine(dir,"pyvenv.cfg")) || File.Exists(Path.Combine(dir,"Scripts","python.exe")))
                        Add(options,Path.Combine(dir,"Scripts","python.exe"),"项目环境 " + name);
                }
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string directory = folder.Trim().Trim('"');
                if (directory.Length == 0 || directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(directory) ||
                    directory.IndexOf(@"\Microsoft\WindowsApps",StringComparison.OrdinalIgnoreCase) >= 0) continue;
                foreach (string name in new[]{"python.exe","python3.exe"})
                {
                    string path=Path.Combine(directory,name);
                    if(File.Exists(path)) Add(options,path,"系统 Python");
                }
            }
            foreach (var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
                foreach (var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
                {
                    try
                    {
                        using (var registry = RegistryKey.OpenBaseKey(hive,view))
                        using (var core=registry.OpenSubKey(@"Software\Python\PythonCore"))
                        {
                            if (core == null) continue;
                            foreach (string release in core.GetSubKeyNames().OrderByDescending(n=>n,StringComparer.OrdinalIgnoreCase))
                            using (var location = core.OpenSubKey(release+@"\InstallPath"))
                            {
                                if(location==null) continue;
                                string path = location.GetValue("ExecutablePath") as string;
                                string directory = location.GetValue("") as string;
                                if(String.IsNullOrEmpty(path) && !String.IsNullOrEmpty(directory)) path=Path.Combine(directory,"python.exe");
                                if(File.Exists(path)) Add(options,path,"已安装 Python");
                            }
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (System.Security.SecurityException) { }
                    catch (IOException) { }
                }
            if(place=="dorm") Add(options,bundled,"随软件附带");
            if (Environment.Is64BitOperatingSystem && Environment.OSVersion.Version.Major >= 10)
            {
                string legacy = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtime", "legacy", "python.exe");
                if (File.Exists(legacy)) Add(options,legacy,"随软件附带的兼容版");
            }
            return options;
        }

        public static PythonEnvironmentResult Resolve(string root,string place,string choice)
        {
            return Resolve(root,place,choice,null);
        }

        public static PythonEnvironmentResult Resolve(string root,string place,string choice,string entryRelative)
        {
            var needs = Requirements(root,entryRelative);
            List<Candidate> options = Candidates(root,place);
            bool automatic = String.IsNullOrEmpty(choice) || choice == "auto";
            if(!automatic)
            {
                string selected=choice=="bundled" ? PythonSession.FindBundledInterpreter() : choice;
                options.RemoveAll(c=>String.Equals(c.Path,selected,StringComparison.OrdinalIgnoreCase));
                options.Insert(0,new Candidate{Path=selected,Label=choice=="bundled"?"指定的自带环境":"指定的解释器"});
            }
            string safe = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"CoursePilot-Probe-"+Guid.NewGuid().ToString("N"))).FullName;
            var previous = new List<string>();
            PythonEnvironmentResult best = null, explicitResult = null, partial = null;
            string query = Path.Combine(safe, "packages.json");
            try
            {
                var packages = needs.Packages.GroupBy(x=>x.Name).Select(g=>new[] {g.Key,g.First().Import}).ToArray();
                File.WriteAllText(query,new JavaScriptSerializer().Serialize(packages),new UTF8Encoding(false));
                foreach(Candidate c in options)
                {
                    PythonEnvironmentResult r;
                    try { r = Inspect(c,needs,safe); }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception ||
                              e is ArgumentException || e is InvalidOperationException || e is InvalidCastException || e is KeyNotFoundException)) throw;
                        r=new PythonEnvironmentResult{Executable=c.Path,Description=c.Label,Dependencies="解释器启动或环境检查失败"};
                    }
                    if (!automatic && explicitResult == null) { explicitResult = r; if (r.Usable) return r; }
                    if (r.Usable)
                    {
                        if (!r.VerifiedDependencies && explicitResult == null)
                        {
                            if (partial == null)
                            {
                                if (previous.Count > 0) r.Description += "。已跳过 " + String.Join("；", previous.Take(3).ToArray());
                                partial = r;
                            }
                            previous.Add(c.Label+"（部分依赖无法核对）");
                            continue;
                        }
                        if (explicitResult != null)
                        {
                            explicitResult.Description += "。可切换到" + c.Label + "（Python " + r.Version + "）：" + c.Path;
                            return explicitResult;
                        }
                        if (previous.Count>0) r.Description += "。已跳过 " + String.Join("；",previous.Take(3).ToArray());
                        return r;
                    }
                    previous.Add(c.Label+"（"+r.Dependencies+"）");
                    if (best == null || r.CanLaunch && (!best.CanLaunch || r.MissingPackages < best.MissingPackages ||
                        r.MissingPackages == best.MissingPackages && r.VersionMismatches < best.VersionMismatches))
                        best = r;
                }
            }
            finally
            {
                try { File.Delete(query); Directory.Delete(safe); } catch(IOException){} catch(UnauthorizedAccessException){}
            }
            if(explicitResult!=null) return explicitResult;
            if(partial!=null) return partial;
            if(best!=null) { best.Description += "。当前未找到完全匹配的环境"; return best; }
            return new PythonEnvironmentResult {Description="未发现 Python 3",Dependencies="请解压完整软件包，或选择本机已有的 python.exe。"};
        }

    }
}
