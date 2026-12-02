# 研码课程助手 1.6 开发交接

研码课程助手是面向学校机房和宿舍的 Windows Forms 课堂工作台。学生在同一窗口编辑代码、阅读 HTML 讲义、运行 Flask 项目，并按需要向 AI 提问或审阅其修改。继续开发时，以 1.6 源码和机房完整包为基线，保持 C# 5、完整版 .NET Framework 4.x 和离线课堂流程可用。

## 用户确认的行为

- 学生可以从零开始。首页的「打开项目文件夹」支持选择或新建空文件夹。在文件树根节点右键新建文件，也可在「整个项目」中请求 AI 起草项目文件。此时项目可以没有活动文档。其他入口继续支持老师模板、单个 Python 文件、独立 HTML 笔记和内置 Flask 示例。
- 权限只约束 AI，学生仍可自己写代码、按 F5。四档权限都保留学生手动编辑、保存、文件管理及本地运行。默认权限先看差异再写入。自动审核只放行对已有 Markdown 的小幅修改，整批新增和删除合计不超过 20 行、1,200 字符，每份文档保留至少一行非空原文。涉及代码或新文件时转入审阅。只读模式写入或撤销 AI 修改时须单次授权。完整访问可直接应用当前项目内的修改，保留备份和撤销。
- 请求期间收紧权限立即生效，之后切回宽松模式也不会给先前请求追加权限。未保存草稿或磁盘文件变化时保留学生的编辑。F5 可选「保存并运行」、运行磁盘版本并保留草稿，或取消。
- 项目模式读取已保存的磁盘文件。「查看上下文」列出全文、节选和仅路径项。模型可以给出多个文件的更改，学生在审阅窗按文件勾选。应用前核对磁盘版本与草稿冲突，应用后可整组撤销。
- HTML 标签在本地自动闭合。输入 `<h1>` 后光标停在起止标签之间，输入“你好”即可完成整行。此功能独立于 AI 的 Tab 补全。
- 小屏幕应能收起项目树并返回工作区。Tab 有建议时接受、Esc 忽略、Ctrl+Z 整次撤销。无建议时保留缩进。1.6 已调整工作台布局、编辑器滚动条、六个下拉框和补全开关。下拉框支持 F4、方向键、Enter 和 Esc。

## 从哪里开始改

以下路径相对于[源码根目录](源码)。在仓库内为 `CoursePilot/源码/`，在 Windows 完整包内为 `源码/`。

| 任务 | 入口文件 |
|---|---|
| 首页、打开项目、草稿、布局 | `src/StartPage.cs`、`src/MainWindow.cs`、`src/DraftActions.cs`、`src/MainLayout.cs` |
| 项目树、恢复、批量修改 | `src/FileManager.cs`、`src/FileManagerStorage.cs`、`src/ProjectFiles.cs`、`src/ProjectChanges.cs` |
| 单文件和整项目 AI、权限 | `src/Assistant.cs`、`src/ProjectAssistant.cs`、`src/ProjectContext.cs`、`src/AiPermissions.cs`、`src/PermissionSettings.cs` |
| 运行环境、F5、标准输入、停止进程树 | `src/RunPanel.cs`、`src/PythonEnvironments.cs`、`src/PythonSession.cs` |
| 1.6 界面交互 | `src/StudioCombo.cs`、`src/EditorScrollHost.cs`、`src/EditorScrollMetrics.cs`、`src/WorkspaceControls.cs` |

## 在 Windows 构建和回归

在安装完整版 .NET Framework 4.8 的 Windows 开发机上，从源码根目录运行以下两条命令。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run.ps1
```

`build.ps1` 调用系统的 .NET Framework C# 编译器，生成带图标和清单的 AnyCPU Windows 程序，默认输出 `dist\研码课程助手.exe`。可传 `-OutputDirectory` 或 `-ReferenceDirectory`。运行或打包时，把发布包的 `runtime\` 放在 EXE 旁。需要重建两套运行时时，在 64 位 Windows 开发机使用本机 Python 运行 `python .\runtime\build_runtime.py`。脚本按 `runtime\wheels.lock.json` 下载、校验、组装依赖并做烟雾测试，默认输出 `dist\runtime\`。已有其他版本时用 `--output` 指定新目录。

发布 ZIP 根目录为 `研码课程助手.exe`、`使用说明.txt`、`源码\` 和 `runtime\`。发布包中的 `runtime\modern\python.exe` 是 Python 3.12.10 x64（Flask 3.1.3），`runtime\legacy\python.exe` 是 Python 3.8.10 x86（Flask 3.0.3）。两者都包含 Flask-SQLAlchemy、SQLite 和 Waitress。注意区别源码目录中存放构建脚本的 `runtime\` 与发布包中存放解释器的同名目录。

`tests\run.ps1` 在临时目录编译、运行 15 个测试程序，覆盖基础接口与本地模拟模型、补全及撤销、编辑器滚动、HTML 标签、讲义读取、草稿、文件管理、项目上下文及批量修改、四档权限、窗口工作流、Python 会话和环境选择。单文件权限用例编入 `PermissionWorkflowTests`。Python 测试先查 `dist\runtime\`，再查源码根目录的上一级 `runtime\`。若两处均未找到可用运行时会尝试本机 Python。验证机房包时应使用包内解释器。单独编译讲义测试要包含 `StudioCombo.cs`。

## 验证边界和下一步

1.6 已在 Mono/Xvfb 与 Wine 中做过窗口交互验证，包括 800×550 小屏、菜单、滚动、下拉选择与取消。权限与对话回归使用本机模拟接口。下一次真机验收优先在 Windows 7 SP1、Windows 10/11 用普通学生账户走一遍「空文件夹 → 新建 app.py → F5 → 停止 → 再次运行」，再测试草稿恢复及校园网真实模型的答疑、Tab 补全和取消。校园配置由使用者在自己的 Windows 账户中导入，凭据使用 Windows DPAPI 保存。测试夹具使用模拟值。

当前完整包的 SHA-256 为 `a8c730eff09dba4d72b3a20afe80b98fd5b3f38155cc1f8eefb25229acd21de3`。其中 EXE 的 SHA-256 为 `445b5da22a0e40812677b67f13e39f7f576493ee83958896ab2821aef03653fd`。本次交接已核对 ZIP 的 CRC 和源码一致性。
