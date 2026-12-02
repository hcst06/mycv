using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    internal static class Smoke
    {
        const string Question = "用课程中的常量过滤无效成绩。";
        const string Previous = "保留现有函数签名。";
        const string Summary = "过滤低于最低标准的成绩。用正负混合列表验证结果。";
        const string Original = "# 计算有效成绩总和\r\nfrom limits import MIN_SCORE\r\n\r\ndef total(scores):\r\n    return sum(scores)\r\n";
        const string ChangedLine = "    return sum(s for s in scores if s >= MIN_SCORE)";
        const string Limits = "MIN_SCORE = 0\n";
        const string Example = "sample = [-1, 10, 8]\n";

        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Failed: " + label);
        }

        static void MustRejectFileAction(Action action, string label)
        {
            try { action(); }
            catch (IOException) { return; }
            throw new InvalidOperationException("Expected file operation to be rejected: " + label);
        }

        static Dictionary<string, object> ObjectValue(object obj)
        {
            return (Dictionary<string, object>)obj;
        }

        // Read only the headers here; Content-Length counts UTF-8 bytes, not characters.
        static string ReadHeaderLine(Stream stream)
        {
            var line = new StringBuilder();
            while (line.Length <= 8192)
            {
                int b = stream.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                if (b == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)b);
            }
            throw new InvalidDataException("Oversized HTTP header");
        }

        static void WriteAscii(Stream stream, string text)
        {
            byte[] data = Encoding.ASCII.GetBytes(text);
            stream.Write(data, 0, data.Length);
        }

        static void CheckRequest(string body)
        {
            var json = new JavaScriptSerializer();
            var request = ObjectValue(json.DeserializeObject(body));
            Check((string)request["model"] == "course-fixture" && !(bool)request["stream"], "wire model and mode");
            var messages = (IList)request["messages"];
            var system = ObjectValue(messages[0]);
            var user = ObjectValue(messages[1]);
            Check(messages.Count == 2 && (string)system["role"] == "system" &&
                  (string)system["content"] == Assistant.Instruction(0) && (string)user["role"] == "user", "roles and instruction");
            var prompt = ObjectValue(json.DeserializeObject((string)user["content"]));
            Check((string)prompt["request"] == Question && (string)prompt["previous_discussion"] == Previous, "request and follow-up");
            var target = ObjectValue(prompt["target"]);
            Check((string)target["path"] == "scores.py" && (string)target["content"] == Original, "complete target file");
            var refs = (IList)prompt["references"];
            Check(refs.Count == 2 && (string)ObjectValue(refs[0])["path"] == "limits.py" &&
                  (string)ObjectValue(refs[0])["content"] == Limits && (string)ObjectValue(refs[1])["path"] == "example.py" &&
                  (string)ObjectValue(refs[1])["content"] == Example, "selected reference files");
            Check(!body.Contains("FIXTURE_PRIVATE") && !body.Contains("FIXTURE_UNSELECTED"), "excluded context");
        }

        static string RequestProposal(string prompt, string proposed)
        {
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int port = ((IPEndPoint)server.LocalEndpoint).Port;
            Exception serverError = null;
            var worker = new Thread(delegate()
            {
                try
                {
                    using (TcpClient client = server.AcceptTcpClient())
                    using (NetworkStream stream = client.GetStream())
                    {
                        stream.ReadTimeout = 4000;
                        stream.WriteTimeout = 4000;
                        Check(ReadHeaderLine(stream).StartsWith("POST /v1/chat/completions HTTP/1."), "request path");
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        string line;
                        while ((line = ReadHeaderLine(stream)).Length > 0)
                        {
                            int colon = line.IndexOf(':');
                            headers.Add(line.Substring(0, colon), line.Substring(colon + 1).Trim());
                        }
                        Check(!headers.ContainsKey("Authorization"), "no credential required");
                        if (headers.ContainsKey("Expect")) WriteAscii(stream, "HTTP/1.1 100 Continue\r\n\r\n");
                        int length = Int32.Parse(headers["Content-Length"]);
                        Check(length > 0 && length < 65536, "request length");
                        byte[] body = new byte[length];
                        for (int offset = 0; offset < length;)
                        {
                            int count = stream.Read(body, offset, length - offset);
                            if (count == 0) throw new EndOfStreamException();
                            offset += count;
                        }
                        CheckRequest(new UTF8Encoding(false, true).GetString(body));
                        var json = new JavaScriptSerializer();
                        string answer = json.Serialize(new { summary = Summary, code = proposed });
                        byte[] response = Encoding.UTF8.GetBytes(json.Serialize(new {
                            choices = new[] { new { finish_reason = "stop", message = new { role = "assistant", content = answer } } }
                        }));
                        WriteAscii(stream, "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " +
                                          response.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(response, 0, response.Length);
                    }
                }
                catch (Exception e) { serverError = e; }
            });
            worker.IsBackground = true;
            worker.Start();
            try
            {
                var cfg = new AiConfig { Name = "custom", Model = "course-fixture", BaseUrl = "http://127.0.0.1:" + port + "/v1" };
                return Providers.Chat(cfg, Assistant.Instruction(0), prompt, CancellationToken.None);
            }
            finally
            {
                server.Stop();
                Check(worker.Join(5000), "fixture server finished");
                if (serverError != null) throw new InvalidOperationException("Loopback fixture failed.", serverError);
            }
        }

        static void CheckStudyPrompts(List<SourceFile> related)
        {
            var json = new JavaScriptSerializer();
            string selected = "浏览器发出 GET /hello 请求";
            string lesson = "UNSELECTED_SECTION\n" + selected;
            string path = @"C:\PrivateTeacher\网络教案\课堂笔记.html";
            string code = "@app.route('/hello')\ndef hello(): return '你好'";
            string prompt = Assistant.StudyPrompt(path, lesson, selected, @"templates\app.py", code,
                related, "GET 是什么意思？", "已经学过 URL。", true);
            var wire = ObjectValue(json.DeserializeObject(prompt));
            var target = ObjectValue(wire["target"]);
            var paired = ObjectValue(wire["paired"]);
            Check((bool)wire["read_only"] && (string)wire["target_kind"] == "课堂笔记" &&
                  (string)wire["previous_discussion"] == "已经学过 URL。", "read-only study metadata");
            Check((string)target["content"] == selected && (string)target["scope"] == "学生选中的片段" &&
                  (string)target["path"] == "课堂笔记.html", "exact note selection");
            Check((string)paired["path"] == "app.py" && (string)paired["content"] == code &&
                  ((IList)wire["references"]).Count == 2, "paired teacher template and references");
            Check(!prompt.Contains("UNSELECTED_SECTION") && !prompt.Contains("PrivateTeacher"), "unselected note and local folders omitted");

            string handout = "UNRELATED_INTRO" + new string('甲', 28000) + "服务器通过 render_template 返回页面。" + new string('乙', 27000);
            string question = "render_template 如何找到模板？";
            wire = ObjectValue(json.DeserializeObject(Assistant.StudyPrompt("讲义.html", handout, null, null, null,
                null, question, "", true)));
            target = ObjectValue(wire["target"]);
            string excerpt = (string)target["content"];
            Check((string)target["scope"] == "文档节选" && excerpt.Contains("服务器通过 render_template") &&
                  !excerpt.Contains("UNRELATED_INTRO") && excerpt.Length <= 20000, "large note relevant excerpt");
            wire = ObjectValue(json.DeserializeObject(Assistant.StudyPrompt("app.py", code, "return '你好'", "讲义.html", handout,
                null, question, "", false)));
            target = ObjectValue(wire["target"]);
            paired = ObjectValue(wire["paired"]);
            Check((string)target["content"] == "return '你好'" && (string)wire["target_kind"] == "模板源码" &&
                  ((string)paired["content"]).Length <= 12000 && ((string)paired["content"]).Contains("render_template") &&
                  (string)paired["scope"] == "文档节选", "code selection with relevant bounded note");
            wire = ObjectValue(json.DeserializeObject(Assistant.StudyPrompt("空.html", "", null, null, null,
                null, "这一节讲什么？", "", true)));
            Check(wire["paired"] == null && ((IList)wire["references"]).Count == 0, "standalone note needs no project");
            string jsonAnswer = "{\"summary\":\"示例\",\"code\":\"print(1)\"}";
            Check(Assistant.Parse(2, jsonAnswer).Code == null, "even a structured model answer cannot become a study edit");
            Console.WriteLine("PASS  Read-only study questions, selected passages, paired lessons and bounded excerpts");
        }

        static void Run(string project)
        {
            Directory.CreateDirectory(project);
            string target = Path.Combine(project, "scores.py");
            Encoding gbk = Encoding.GetEncoding(936);
            byte[] originalBytes = gbk.GetBytes(Original);
            File.WriteAllBytes(target, originalBytes);
            File.WriteAllText(Path.Combine(project, "limits.py"), Limits);
            File.WriteAllText(Path.Combine(project, "example.py"), Example);
            File.WriteAllText(Path.Combine(project, "other.py"), "# FIXTURE_UNSELECTED");
            Directory.CreateDirectory(Path.Combine(project, "private"));
            string[] privateNames = { "private\\grades.py", ".env", "校园大模型配置说明.txt" };
            foreach (string name in privateNames) File.WriteAllText(Path.Combine(project, name), "FIXTURE_PRIVATE");
            var visible = ProjectFiles.List(project);
            Check(visible.Count == 4 && visible.Contains("scores.py"), "file list");
            foreach (string name in privateNames)
            {
                Check(!visible.Contains(name), "private file hidden");
                MustRejectFileAction(delegate { ProjectFiles.Read(project, name); }, "private file denied");
            }
            MustRejectFileAction(delegate { ProjectFiles.Read(project, "..\\outside.py"); }, "parent traversal denied");
            Console.WriteLine("PASS  Project discovery and private file exclusions");

            SourceFile source = ProjectFiles.Read(project, "scores.py");
            var related = new List<SourceFile> { ProjectFiles.Read(project, "limits.py"), ProjectFiles.Read(project, "example.py") };
            CheckStudyPrompts(related);
            string prompt = Assistant.Prompt(source, related, Question, Previous);
            string expected = Original.Replace("    return sum(scores)", ChangedLine);
            string proposed = expected.Replace("\r\n", "\n");
            Suggestion suggestion = Assistant.Parse(0, RequestProposal(prompt, proposed));
            Check(suggestion.Summary == Summary && suggestion.Code == proposed, "proposal parser");
            Console.WriteLine("PASS  OpenAI-compatible HTTP exchange with two context files");
            string prepared = ProjectFiles.Prepare(source, suggestion.Code);
            Check(prepared == expected, "CRLF preservation");
            string diff = Diff.Preview(source.Text, prepared);
            Check(diff.Contains("-     return sum(scores)") && diff.Contains("+ " + ChangedLine), "removed and added lines");
            Check(File.ReadAllBytes(target).SequenceEqual(originalBytes), "preview is read-only");
            string backup = ProjectFiles.Apply(source, prepared);
            Check(File.ReadAllBytes(backup).SequenceEqual(originalBytes), "byte-exact backup");
            Check(File.ReadAllBytes(target).SequenceEqual(gbk.GetBytes(expected)), "GBK output");
            SourceFile applied = ProjectFiles.Read(project, "scores.py");
            Check(applied.Text == expected && ProjectFiles.List(project).Count == 4, "new content and hidden backups");
            ProjectFiles.Restore(applied, backup);
            Check(File.ReadAllBytes(target).SequenceEqual(originalBytes), "byte-exact undo");
            Console.WriteLine("PASS  GBK and CRLF diff, application, backup and undo");

            File.WriteAllText(target, "# independent edit\n", gbk);
            byte[] external = File.ReadAllBytes(target);
            MustRejectFileAction(delegate { ProjectFiles.Apply(source, prepared); }, "stale apply");
            MustRejectFileAction(delegate { ProjectFiles.Restore(applied, backup); }, "stale undo");
            Check(File.ReadAllBytes(target).SequenceEqual(external), "external edit preserved");
            Console.WriteLine("PASS  Concurrent user edits preserved on apply and undo");

            string explanation = "total 函数把输入的成绩相加。";
            Suggestion explained = Assistant.Parse(2, explanation);
            Check(explained.Code == null && explained.Summary == explanation, "explanation cannot be applied");
            Suggestion malformed = Assistant.Parse(0, "{\"summary\":\"只有摘要\"}");
            Check(malformed.Code == null && !String.IsNullOrEmpty(malformed.Summary), "incomplete proposal cannot be applied");
            Check(Assistant.Parse(0, "plain text").Code == null, "free-form proposal cannot be applied");
            string wrapped = "<think>internal</think>\n```json\n{\"summary\":\"done\",\"code\":\"print(1)\"}\n```";
            Check(Assistant.Parse(0, wrapped).Code == "print(1)", "compatible server wraps the final JSON");
            Check(Assistant.Parse(2, "<think>internal</think>\nanswer").Summary == "answer", "only final answer displayed");
            Console.WriteLine("PASS  Explanation and malformed reply stay read-only");
        }

        static int Main(string[] args)
        {
            try
            {
                if (args.Length != 1 || Directory.Exists(args[0]) || File.Exists(args[0]))
                    throw new ArgumentException("Supply the unused temporary project path from run.ps1.");
                Run(args[0]);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
    }
}
