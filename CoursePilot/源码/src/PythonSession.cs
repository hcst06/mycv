using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace CoursePilot
{
    internal sealed class PythonSession : IDisposable
    {
        private static readonly object LaunchGate = new object();
        private readonly object gate = new object();
        private readonly BlockingCollection<string> input = new BlockingCollection<string>(128);
        private readonly Action<string> output;
        private readonly Action<int> exited;
        private SafeFileHandle job, process;
        private bool finished;

        private PythonSession(Action<string> output, Action<int> exited)
        {
            this.output = output;
            this.exited = exited;
        }

        private static string RuntimeFile(string edition)
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtime", edition, "python.exe");
        }

        public static string FindBundledInterpreter()
        {
            string modern = RuntimeFile("modern");
            if (Environment.Is64BitOperatingSystem && Environment.OSVersion.Version.Major >= 10 && File.Exists(modern))
                return modern;
            string legacy = RuntimeFile("legacy");
            return File.Exists(legacy) ? legacy : null;
        }

        public static string FindInterpreter(string projectRoot)
        {
            if (!String.IsNullOrEmpty(projectRoot))
            {
                foreach (string env in new[] { ".venv", "venv" })
                {
                    string candidate = Path.Combine(projectRoot, env, "Scripts", "python.exe");
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
            }
            string bundled = FindBundledInterpreter();
            if (bundled != null) return bundled;
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string directory = folder.Trim().Trim('"');
                if (directory.Length == 0 || directory.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                    !Path.IsPathRooted(directory)) continue;
                foreach (string name in new[] { "python.exe", "python3.exe" })
                {
                    string candidate = Path.Combine(directory, name);
                    if (candidate.IndexOf(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        public static PythonSession Start(string interpreter, string script, string cwd, Action<string> output, Action<int> exited)
        {
            string program = Path.GetFullPath(interpreter);
            string source = Path.GetFullPath(script);
            string workingDirectory = Path.GetFullPath(cwd);
            if (!File.Exists(program)) throw new FileNotFoundException("找不到选定的 Python 解释器。", program);
            if (!File.Exists(source)) throw new FileNotFoundException("找不到要运行的 Python 程序。", source);
            if (!Directory.Exists(workingDirectory)) throw new DirectoryNotFoundException("项目目录不存在。");
            bool bundled = String.Equals(program, RuntimeFile("legacy"), StringComparison.OrdinalIgnoreCase) ||
                           String.Equals(program, RuntimeFile("modern"), StringComparison.OrdinalIgnoreCase);
            // Paths cannot contain a double quote on Windows; both arguments here name files, never directories.
            string args = "\"" + program + "\"" + (bundled ? " -E -s" : "") + " -X utf8 -u \"" + source + "\"";
            var session = new PythonSession(output, exited);
            // Avoid another runner inheriting the brief-lived child pipe handles during startup.
            lock (LaunchGate) session.Launch(program, args, workingDirectory);
            return session;
        }

        private static IntPtr PythonEnvironment()
        {
            var values = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables()) values[(string)entry.Key] = (string)entry.Value;
            values["PYTHONIOENCODING"] = "utf-8";
            values["PYTHONUNBUFFERED"] = "1";
            var block = new StringBuilder();
            foreach (var entry in values) block.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
            block.Append('\0');
            return Marshal.StringToHGlobalUni(block.ToString());
        }

        private static void Require(bool success)
        {
            if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        private static void Close(SafeFileHandle handle)
        {
            if (handle != null) handle.Dispose();
        }

        // Create the process suspended so even a very fast script's children belong to our job.
        private void Launch(string program, string args, string cwd)
        {
            SafeFileHandle parentRead = null, parentWrite = null, childRead = null, childWrite = null;
            SafeFileHandle firstThread = null;
            IntPtr environment = IntPtr.Zero;
            try
            {
                var sa = new SecurityAttributes { Length = Marshal.SizeOf(typeof(SecurityAttributes)), Inherit = 1 };
                Require(CreatePipe(out parentRead, out childWrite, ref sa, 0));
                Require(SetHandleInformation(parentRead, 1, 0));
                Require(CreatePipe(out childRead, out parentWrite, ref sa, 0));
                Require(SetHandleInformation(parentWrite, 1, 0));
                job = CreateJobObject(IntPtr.Zero, null);
                Require(!job.IsInvalid);
                var limits = new JobLimits();
                limits.Basic.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                Require(SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(JobLimits))));
                environment = PythonEnvironment();
                var startup = new Startup { Size = Marshal.SizeOf(typeof(Startup)), Flags = 0x100,
                    Input = childRead.DangerousGetHandle(), Output = childWrite.DangerousGetHandle(), Error = childWrite.DangerousGetHandle() };
                const uint flags = 0x08000000 | 0x00000400 | 0x00000004; // no window, Unicode environment, suspended
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    ProcInfo info;
                    // On older Windows a host job may allow breakaway but forbid nesting.
                    uint creationFlags = attempt == 0 ? flags : flags | 0x01000000;
                    Require(CreateProcess(program, new StringBuilder(args), IntPtr.Zero, IntPtr.Zero, true, creationFlags,
                                          environment, cwd, ref startup, out info));
                    process = new SafeFileHandle(info.Process, true);
                    firstThread = new SafeFileHandle(info.Thread, true);
                    if (AssignProcessToJobObject(job, process)) break;
                    int error = Marshal.GetLastWin32Error();
                    TerminateProcess(process, 1);
                    if (attempt != 0 || error != 5) throw new Win32Exception(error);
                    Close(firstThread); Close(process);
                }
                Close(childRead); Close(childWrite);
                Require(ResumeThread(firstThread) != UInt32.MaxValue);
                var readPipe = parentRead;
                var writePipe = parentWrite;
                Thread reader = Worker(delegate { ReadOutput(readPipe); });
                Thread writer = Worker(delegate { WriteInput(writePipe); });
                Worker(delegate { MonitorProcess(reader, writer); });
                parentRead = parentWrite = null; // now owned by the worker threads
            }
            catch
            {
                if (process != null && !process.IsClosed && !process.IsInvalid) TerminateProcess(process, 1);
                Close(job); Close(process);
                throw;
            }
            finally
            {
                Close(firstThread); Close(childRead); Close(childWrite); Close(parentRead); Close(parentWrite);
                if (environment != IntPtr.Zero) Marshal.FreeHGlobal(environment);
            }
        }

        private static Thread Worker(ThreadStart action)
        {
            var thread = new Thread(action) { IsBackground = true };
            thread.Start();
            return thread;
        }

        private void ReadOutput(SafeFileHandle pipe)
        {
            try
            {
                using (var stream = new FileStream(pipe, FileAccess.Read))
                using (var reader = new StreamReader(stream, new UTF8Encoding(false), false))
                {
                    var chars = new char[2048];
                    int count;
                    while ((count = reader.Read(chars, 0, chars.Length)) > 0)
                        if (output != null) output(new string(chars, 0, count));
                }
            }
            catch (IOException) { } // broken pipe at process shutdown
            catch (InvalidOperationException) { } // UI may already be closing
            finally { Close(pipe); }
        }

        private void WriteInput(SafeFileHandle pipe)
        {
            try
            {
                using (var stream = new FileStream(pipe, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.AutoFlush = true;
                    foreach (string line in input.GetConsumingEnumerable()) writer.WriteLine(line);
                }
            }
            catch (IOException) { }
            finally { Close(pipe); }
        }

        private void MonitorProcess(Thread reader, Thread writer)
        {
            WaitForSingleObject(process, UInt32.MaxValue);
            uint code;
            if (!GetExitCodeProcess(process, out code)) code = UInt32.MaxValue;
            lock (gate)
            {
                finished = true;
                input.CompleteAdding();
                // Close any leftover descendants before draining the shared stdout pipe.
                Close(job); Close(process);
            }
            reader.Join();
            writer.Join();
            input.Dispose();
            try { if (exited != null) exited(unchecked((int)code)); }
            catch (InvalidOperationException) { }
        }

        public void SendLine(string text)
        {
            lock (gate)
            {
                if (finished) throw new InvalidOperationException("程序已结束。");
                if (!input.TryAdd(text ?? "")) throw new InvalidOperationException("等待发送的输入过多，请稍后重试。");
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                if (!finished && !job.IsClosed) TerminateJobObject(job, 1);
            }
        }

        public void Dispose() { Stop(); }

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Startup
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
            public short Show, ReservedSize;
            public IntPtr ReservedPtr, Input, Output, Error;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct ProcInfo { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long UserTime, JobTime; public uint Flags; public UIntPtr MinMem, MaxMem;
            public uint ActiveProcesses; public UIntPtr Affinity; public uint Priority, Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            public BasicLimits Basic;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMem, JobMem, PeakProcess, PeakJob;
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SecurityAttributes sa, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref JobLimits limits, uint length);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeFileHandle process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(SafeFileHandle job, uint code);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processSecurity,
            IntPtr threadSecurity, bool inheritHandles, uint flags, IntPtr environment, string directory, ref Startup startup, out ProcInfo process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(SafeFileHandle process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(SafeFileHandle thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(SafeFileHandle handle, uint timeout);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeFileHandle process, out uint code);
    }
}
