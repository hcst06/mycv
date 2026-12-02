using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CoursePilot
{
    internal static class PythonSessionTests
    {
        const string Fixture = @"import subprocess
import sys
import time

print('测试标准错误', file=sys.stderr)
choice = input('请输入姓名：')
print('收到：' + choice)
if choice == '报错':
    raise ValueError('测试异常')
if choice == '等待':
    child = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(90)'])
    print('CHILD=' + str(child.pid))
    time.sleep(90)
";

        private static void Check(string interpreter, string script, string response)
        {
            var output = new StringBuilder();
            int exitCode = -1, childPid = 0;
            using (var prompt = new ManualResetEvent(false))
            using (var childStarted = new ManualResetEvent(false))
            using (var ended = new ManualResetEvent(false))
            using (var session = PythonSession.Start(interpreter, script, Path.GetDirectoryName(script), delegate(string chunk) {
                output.Append(chunk);
                string captured = output.ToString();
                if (captured.Contains("请输入姓名：")) prompt.Set();
                if (response == "等待")
                {
                    Match pid = Regex.Match(captured, @"CHILD=(\d+)\s");
                    if (pid.Success) { childPid = Int32.Parse(pid.Groups[1].Value); childStarted.Set(); }
                }
            }, delegate(int code) { exitCode = code; ended.Set(); }))
            {
                if (!prompt.WaitOne(15000)) throw new Exception("input() prompt missing.");
                session.SendLine(response);
                if (response == "等待")
                {
                    if (!childStarted.WaitOne(15000)) throw new Exception("Child startup timed out.");
                    session.Stop();
                }
                if (!ended.WaitOne(15000)) throw new Exception("Interpreter did not exit.");
                string complete = output.ToString();
                if (!complete.Contains("收到：" + response) || !complete.Contains("测试标准错误"))
                    throw new Exception("Missing UTF-8 standard input or output.");
                if (response == "小林" && exitCode != 0) throw new Exception("Unexpected exit code.");
                if (response == "报错" && (exitCode == 0 || !complete.Contains("Traceback") || !complete.Contains("ValueError: 测试异常")))
                    throw new Exception("Missing traceback or failure exit code.");
                if (childPid != 0)
                {
                    try { using (var child = Process.GetProcessById(childPid)) if (!child.HasExited) throw new Exception("Child still running after Stop."); }
                    catch (ArgumentException) { } // The child has already been reaped.
                }
            }
        }

        public static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 2)
            {
                Console.Error.WriteLine("Usage: PythonSessionTests <temporary-stage-directory> [python.exe]");
                return 2;
            }
            string fixture = Path.Combine(Path.GetFullPath(args[0]), "终端 测试-" + Guid.NewGuid().ToString("N"));
            string script = Path.Combine(fixture, "交互 练习.py");
            try
            {
                string interpreter = args.Length == 2 ? args[1] : PythonSession.FindInterpreter(null);
                if (String.IsNullOrEmpty(interpreter)) throw new Exception("Pass the path of a Python 3 interpreter as the second argument.");
                Directory.CreateDirectory(fixture);
                File.WriteAllText(script, Fixture, new UTF8Encoding(false));
                Check(interpreter, script, "小林");
                Check(interpreter, script, "报错");
                Check(interpreter, script, "等待");
                Console.WriteLine("PASS  Python prompt, UTF-8 stdin/stdout/stderr, traceback and process tree shutdown");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            finally
            {
                if (File.Exists(script)) File.Delete(script);
                if (Directory.Exists(fixture)) Directory.Delete(fixture);
            }
        }
    }
}
