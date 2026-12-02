using System;
using System.IO;
using System.Text;

namespace CoursePilot
{
    internal static class EnvironmentTests
    {
        private static void Expect(bool value, string label)
        {
            if (!value) throw new Exception(label);
        }

        private static void CheckSettings(string folder, string interpreter)
        {
            var settings = EnvironmentPreferences.Load(folder);
            Expect(settings.Place == "room" && settings.CurrentChoice() == "auto" && settings.Dorm == "auto", "Incorrect profile defaults");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "python-choice.txt"), interpreter);
            settings = EnvironmentPreferences.Load(folder);
            Expect(settings.Room == interpreter && settings.Dorm == interpreter, "Prior interpreter choice was lost");
            settings.Place = "dorm";
            settings.Room = "bundled";
            settings.Dorm = "auto";
            settings.Save(folder);
            settings = EnvironmentPreferences.Load(folder);
            Expect(settings.Place == "dorm" && settings.CurrentChoice() == "auto" && settings.Room == "bundled", "Room and dorm choices leaked");
        }

        private static void CheckResolution(string project, string interpreter)
        {
            string packages = Path.Combine(project, "requirements.txt");
            string pythonPin = Path.Combine(project, ".python-version");
            string script = Path.Combine(project, "服务端.py");
            File.WriteAllText(Path.Combine(project, "main.py"), "import socket\n", Encoding.UTF8);
            string poison = "open(r'" + Path.Combine(project,"probe-ran.txt").Replace("'", "\\'") + "','w').write('ran')\n";
            File.WriteAllText(Path.Combine(project, "sitecustomize.py"), poison);
            File.WriteAllText(Path.Combine(project, "flask.py"), poison);
            Environment.SetEnvironmentVariable("PYTHONPATH", project);
            string fake = Path.Combine(project, ".venv");
            string launcher = Path.Combine(fake, "Scripts", "python.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(launcher));
            File.WriteAllText(launcher,"This copied environment has no valid base interpreter.");
            File.WriteAllText(Path.Combine(fake,"pyvenv.cfg"),"home = " + Path.Combine(project,"gone") + "\n");

            Environment.SetEnvironmentVariable("PATH",Path.GetDirectoryName(interpreter) + ";" + Environment.GetEnvironmentVariable("PATH"));
            var selected = PythonEnvironments.Resolve(project, "dorm", "auto");
            Expect(selected.CanLaunch && selected.Usable && selected.Description.Contains(".venv"), "Broken copied venv did not fall back");
            Expect(selected.VerifiedDependencies && !selected.Dependencies.Contains("flask"), "Standard-library script unexpectedly required Flask");
            var broken = PythonEnvironments.Resolve(project, "dorm", launcher);
            Expect(!broken.CanLaunch && broken.Description.Contains("可切换"), "Explicit broken interpreter silently switched");

            File.WriteAllText(script, "from flask import Flask\n"); // only static inspection is allowed
            var inferred = PythonEnvironments.Resolve(project,"room",interpreter,"服务端.py");
            Expect(inferred.CanLaunch && inferred.Dependencies.Contains("flask"), "Selected nonstandard entry script was omitted");
            Expect(!File.Exists(Path.Combine(project,"probe-ran.txt")), "A project module or sitecustomize executed during inspection");

            File.WriteAllText(packages,"coursepilot-nonexistent-fixture==999.1\n");
            var missing = PythonEnvironments.Resolve(project,"dorm",interpreter);
            Expect(missing.CanLaunch && !missing.Usable && missing.Dependencies.Contains("缺少"), "Missing distribution not surfaced");
            File.WriteAllText(packages,"pkg[optional] ; python_version < '3.13'\n");
            var unknown = PythonEnvironments.Resolve(project,"dorm",interpreter);
            Expect(unknown.CanLaunch && unknown.Usable && !unknown.VerifiedDependencies, "Unsupported syntax reported as verified");
            File.WriteAllText(packages,"");
            File.WriteAllText(pythonPin,"0.0");
            var mismatch = PythonEnvironments.Resolve(project,"room",interpreter);
            Expect(mismatch.CanLaunch && !mismatch.Usable && mismatch.Dependencies.Contains("项目要求 Python"), "Python version mismatch not reported");
            File.Delete(pythonPin);
            File.WriteAllText(Path.Combine(project,"pyproject.toml"),"[project]\nrequires-python = '>=3.0,<4.0'\n");
            var range = PythonEnvironments.Resolve(project,"room",interpreter);
            Expect(range.CanLaunch && range.Usable && range.VerifiedDependencies, "Valid Python version range rejected");
            if (inferred.Usable && inferred.VerifiedDependencies)
            {
                File.WriteAllText(packages,"Flask>=1.0,<999\n");
                Expect(PythonEnvironments.Resolve(project,"room",interpreter).VerifiedDependencies,"Valid Flask range rejected");
                File.WriteAllText(packages,"Flask==999.0.0\n");
                var exact = PythonEnvironments.Resolve(project,"room",interpreter);
                Expect(exact.CanLaunch && !exact.Usable && exact.Dependencies.Contains("已装"), "Installed package with wrong pin treated as missing/matched");
            }
        }

        public static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 2) { Console.Error.WriteLine("Usage: EnvironmentTests <temporary-stage-directory> [python.exe]"); return 2; }
            string project = Path.Combine(Path.GetFullPath(args[0]), "env-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                string interpreter = args.Length == 2 ? args[1] : PythonSession.FindInterpreter(null);
                Expect(!String.IsNullOrEmpty(interpreter) && File.Exists(interpreter), "Select an available Python 3 interpreter");
                Directory.CreateDirectory(project);
                CheckSettings(Path.Combine(project,"settings"),interpreter);
                CheckResolution(project,interpreter);
                Console.WriteLine("PASS  Room/dorm profiles, copied venv fallback, isolated probing, selected script and dependency versions");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            finally { if (Directory.Exists(project)) Directory.Delete(project,true); }
        }
    }
}
