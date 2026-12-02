using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    internal static class CompletionTests
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        private static string Parsed(string insertion, string prefix, string suffix)
        {
            return CodeCompletion.Parse(Json.Serialize(new { insert = insertion }), prefix, suffix);
        }
        private static void Fragments()
        {
            Check(Parsed("print(name)", "pri", "") == "nt(name)", "partial identifier echoed by model");
            Check(Parsed("    return total", "def value():\n    ", "") == "return total", "existing indentation");
            Check(Parsed("\n    return total", "def value():", "") == "\n    return total", "new line indentation");
            Check(Parsed("item\r\n\treturn item", "value = ", "") == "item\n\treturn item", "CRLF and tab preservation");
            Check(Parsed("    total = len(items)", "def f():\n    total = len(", "") == "items)", "whole partial line echo");
            Check(Parsed("def f():\n    return 3", "def f():\n    ", "") == "return 3", "multiple lines of prefix echo");
            Check(Parsed("value)", "print(", ")") == "value", "existing right parenthesis");
            Check(Parsed("len(items)", "print(", ")") == "len(items)", "nested right parenthesis");
            Check(Parsed("len(items))", "print(", ")") == "len(items)", "nested and redundant right parenthesis");
            Check(Parsed("\"name\")", "print(", ")") == "\"name\"", "string and redundant right parenthesis");
            Check(Parsed("hello\")", "print(\"", "\")") == "hello", "existing string and call terminators");
            Check(Parsed("def hello():\n    pass", "x=1\n", "def hello():\n    pass\n") == "", "whole suffix echoed");
            Check(Parsed("build()\n    return x", "    x = ", "\n    return x\n") == "build()", "same following line");
            Check(Parsed("a\nb\nc\nd\ne", "", "") == "" && Parsed(new string('x', 605), "", "") == "", "bounded insert");
            string wrapped = "<think>plan</think>\n\u0060\u0060\u0060json\n{\"insert\":\"eturn\"}\n\u0060\u0060\u0060";
            Check(CodeCompletion.Parse(wrapped, "r", "") == "eturn", "reasoning and JSON wrappers");
            Check(CodeCompletion.Parse("Here is the code", "", "") == "" &&
                  CodeCompletion.Parse("{\"insert\":\"code\",\"explanation\":\"words\"}", "", "") == "" &&
                  CodeCompletion.Parse("{\"insert\":true}", "", "") == "" &&
                  CodeCompletion.Parse("{\"insert\":\"code\"} trailing", "", "") == "" &&
                  Parsed("下面是补全内容", "", "") == "", "non-insertion replies suppressed");
        }
        private static void Local()
        {
            string valid = "def calculate_total():\n    return 0\nresult = calc";
            Check(CodeCompletion.LocalSuffix("app.py", valid, valid.Length) == "ulate_total", "same-file identifier");
            string ambiguous = "def calculate_tax(): pass\n" + valid;
            Check(CodeCompletion.LocalSuffix("app.py", ambiguous, ambiguous.Length) == "", "ambiguous symbol");
            string exact = "calc = 1\n" + valid;
            Check(CodeCompletion.LocalSuffix("app.py", exact, exact.Length) == "", "shorter valid symbol");
            string prose = "# calculate_total\nmessage = '''calculate_total'''\nvalue = calc";
            Check(CodeCompletion.LocalSuffix("app.py", prose, prose.Length) == "", "comment and string ignored");
            string comment = "calculate_total()\n# calc";
            Check(CodeCompletion.LocalSuffix("app.py", comment, comment.Length) == "", "caret in comment");
            string word = "calculate_total()\nprint(calculate_total)";
            Check(CodeCompletion.LocalSuffix("app.py", word, word.LastIndexOf("calculate_total") + 4) == "", "partial with existing suffix");
            Check(!CodeCompletion.ShouldRequest("notes.txt", valid, valid.Length) &&
                  !CodeCompletion.ShouldRequest("app.py", "    ", 4) &&
                  CodeCompletion.ShouldRequest("app.py", "def f():\n    ", 13) &&
                  CodeCompletion.ShouldRequest("page.html", "<di", 3), "scope and indented blank lines");
        }

        private static Dictionary<string, object> ObjectValue(object value) { return (Dictionary<string, object>)value; }

        private static void AssertWire(NetworkStream stream)
        {
            stream.ReadTimeout = 5000; stream.WriteTimeout = 5000;
            string header;
            using (var bytes = new MemoryStream())
            {
                int matches = 0;
                const string stop = "\r\n\r\n";
                while (matches < stop.Length)
                {
                    int b = stream.ReadByte();
                    if (b < 0 || bytes.Length > 32768) throw new InvalidDataException("HTTP header");
                    bytes.WriteByte((byte)b);
                    matches = b == stop[matches] ? matches + 1 : (b == '\r' ? 1 : 0);
                }
                header = Encoding.ASCII.GetString(bytes.ToArray());
            }
            Check(header.StartsWith("POST /v1/chat/completions "), "existing chat route");
            int length = 0;
            foreach (string line in header.Split('\n'))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = Int32.Parse(line.Substring(15).Trim());
            Check(length > 0 && length < 24000, "bounded HTTP body");
            if (header.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                byte[] accept = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                stream.Write(accept, 0, accept.Length);
            }
            byte[] buffer = new byte[length];
            for (int i = 0; i < length;)
            {
                int n = stream.Read(buffer, i, length - i);
                if (n == 0) throw new EndOfStreamException();
                i += n;
            }
            string payload = Encoding.UTF8.GetString(buffer);
            var data = ObjectValue(Json.DeserializeObject(payload));
            var messages = (IList)data["messages"];
            var user = ObjectValue(Json.DeserializeObject((string)ObjectValue(messages[1])["content"]));
            Check((string)data["model"] == "test-model" && (int)data["max_tokens"] == 256 &&
                  !(bool)data["stream"] && messages.Count == 2, "model and completion token budget");
            Check(((string)user["prefix"]).Length <= 3000 && ((string)user["suffix"]).Length <= 1000 &&
                  (string)user["file"] == "app.py" && ((string)user["prefix"]).EndsWith("pri") &&
                  !payload.Contains("EXCLUDED_"), "bounded local context and filename");
            byte[] result = Encoding.UTF8.GetBytes(Json.Serialize(new { choices = new[] {
                new { finish_reason = "stop", message = new { content = "{\"insert\":\"nt(name)\"}" } } } }));
            byte[] responseHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " +
                result.Length + "\r\nConnection: close\r\n\r\n");
            stream.Write(responseHeader, 0, responseHeader.Length); stream.Write(result, 0, result.Length);
        }

        private static void Wire()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            Exception fixtureError = null;
            var worker = new Thread(delegate() {
                try { using (var client = listener.AcceptTcpClient()) using (var stream = client.GetStream()) AssertWire(stream); }
                catch (Exception ex) { fixtureError = ex; }
            });
            worker.IsBackground = true; worker.Start();
            try
            {
                var config = new AiConfig { BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1", Model = "test-model" };
                string prefix = "EXCLUDED_BEFORE" + new string('a', 3200) + "\npri";
                string source = prefix + new string('z', 1100) + "EXCLUDED_AFTER";
                string insert = CodeCompletion.Suggest(config, @"EXCLUDED_DIRECTORY\app.py", source, prefix.Length, CancellationToken.None);
                Check(insert == "nt(name)", "completion through actual provider");
                var cancel = new CancellationToken(true);
                bool stopped = false;
                try { CodeCompletion.Suggest(config, "app.py", "pri", 3, cancel); }
                catch (OperationCanceledException) { stopped = true; }
                Check(stopped, "cancelled completion");
            }
            finally
            {
                listener.Stop();
                Check(worker.Join(3000), "fixture shutdown");
                if (fixtureError != null) throw fixtureError;
            }
        }
        public static int Main()
        {
            try { Fragments(); Local(); Wire(); Console.WriteLine("PASS  Cursor completion, local symbols, indentation, suffix overlap, bounded HTTP context and cancellation"); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }
}
