using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("研码课程助手")]
[assembly: AssemblyDescription("计算机网络应用程序开发 · 课堂学习工作台")]
[assembly: AssemblyProduct("研码课程助手")]
[assembly: AssemblyCompany("老穆 · hcst")]
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyFileVersion("1.6.0.0")]

namespace CoursePilot
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--import-campus")
            {
                try { Providers.Save(true, Providers.ImportCampus(args[1])); return 0; }
                catch { return 2; }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string initial = null;
            if (args.Length == 1)
            {
                string path = args[0];
                if (Directory.Exists(path) || (File.Exists(path) &&
                    (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
                     path.EndsWith(".py", StringComparison.OrdinalIgnoreCase))))
                    initial = Path.GetFullPath(path);
            }
            Application.Run(new MainWindow(initial));
            return 0;
        }
    }

    internal static class Workspace
    {
        public static readonly string Local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CoursePilot");
        public static string Last()
        {
            try { return File.ReadAllText(Path.Combine(Local, "last-project.txt")); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        public static void Remember(string path)
        {
            try { Directory.CreateDirectory(Local); File.WriteAllText(Path.Combine(Local, "last-project.txt"), path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public static string Example()
        {
            string parent = Path.Combine(Local, "示例项目");
            string dir = Path.Combine(parent, "Flask 问候页");
            if (Directory.Exists(dir)) return dir;
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                string templates = Directory.CreateDirectory(Path.Combine(staging, "templates")).FullName;
                var utf8 = new UTF8Encoding(false);
                File.WriteAllText(Path.Combine(staging, "app.py"), ApplicationExample, utf8);
                File.WriteAllText(Path.Combine(templates, "hello.html"), TemplateExample, utf8);
                File.WriteAllText(Path.Combine(staging, "课堂笔记.html"), NoteExample, utf8);
                // Publish the sample only after all three files exist. Later visits preserve student edits.
                try { Directory.Move(staging, dir); }
                catch (IOException) { if (!Directory.Exists(dir)) throw; }
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            return dir;
        }

        const string ApplicationExample = @"import sys

try:
    from flask import Flask, render_template, request
except ImportError:
    sys.exit('当前解释器无法导入 Flask。可点击底部“机房环境”或“宿舍环境”选择随包 Python；若要使用自己的环境，请在系统命令提示符中执行：\n""{}"" -m pip install Flask'.format(sys.executable))

app = Flask(__name__)


@app.route(""/"")
@app.route(""/hello"")
def hello():
    name = request.args.get(""name"", ""同学"")
    return render_template(""hello.html"", name=name)


if __name__ == ""__main__"":
    app.run(host=""127.0.0.1"", port=5000, debug=False)
";

        const string TemplateExample = @"<!doctype html>
<html lang=""zh-CN"">
<head>
    <meta charset=""utf-8"">
    <title>课堂问候页</title>
</head>
<body>
    <h1>你好，{{ name }}！</h1>
    <form action=""/hello"" method=""get"">
        <label>姓名 <input name=""name"" required></label>
        <button type=""submit"">发送问候</button>
    </form>
</body>
</html>
";

        const string NoteExample = @"<!doctype html>
<html lang=""zh-CN"">
<head><meta charset=""utf-8""><title>从请求到页面</title></head>
<body>
<h1>从请求到页面</h1>
<p>计算机网络应用程序开发 · 研码内置示例笔记</p>
<h2>一个问题</h2>
<p>访问 /hello?name=Lin 时，浏览器怎样得到“你好，Lin！”这行文字？对照 app.py 和 templates/hello.html，跟着一次请求往下看。</p>
<h2>跟踪这次请求</h2>
<ol>
    <li>浏览器发送 GET 请求。/hello 是路径，问号后面的 name=Lin 是查询参数。</li>
    <li>Flask 根据 @app.route(""/hello"") 找到 hello 函数。request.args.get(""name"", ""同学"") 取出参数值 Lin。省略 name 参数时得到默认值“同学”。</li>
    <li>render_template(""hello.html"", name=name) 把名字交给模板。服务器将 {{ name }} 替换成 Lin，把生成的 HTML 随响应发回浏览器。</li>
</ol>
<h2>动手验证</h2>
<p>在项目中选择 app.py，选用装有 Flask 的 Python 3 解释器，按 F5 运行，再点「打开网页」。也可以在项目目录的系统终端运行：</p>
<pre><code>python app.py</code></pre>
<p>在浏览器中分别访问下面两个地址，观察问候语的变化。也可以在表单中输入名字并提交，看看地址栏怎样改变。</p>
<pre><code>http://127.0.0.1:5000/hello
http://127.0.0.1:5000/hello?name=Lin</code></pre>
<h2>想一想</h2>
<p>如果把输入框的 name 属性改为 nickname，却没有改 app.py 里的键，提交表单后会显示哪个名字？试着用一次请求解释原因。</p>
</body>
</html>
";
    }
}
