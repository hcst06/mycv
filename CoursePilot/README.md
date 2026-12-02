# 研码课程助手 1.6

用于 Python、Flask 和 HTML 实训的 Windows 桌面工作台。学生可以在同一个窗口管理课程文件、读课堂笔记、按 F5 运行程序，也可以让 AI 对照整个项目提出并应用多文件修改。

[下载适用于 Windows 的完整包（23.8 MiB）](https://raw.githubusercontent.com/hcst06/mycv/coursepilot-v1.6/CoursePilot/releases/CoursePilot-Windows-v1.6.zip) · [发布记录](https://github.com/hcst06/mycv/releases/tag/coursepilot-v1.6) · [开发与 AI 接手说明](AGENTS.md) · [使用说明](使用说明.txt)

## 第一次使用

1. 解压完整包，让 `研码课程助手.exe` 与 `runtime` 文件夹位于同一目录。双击程序。
2. 在首页点「打开项目文件夹」。选择空文件夹可以从零开始，选择已有文件夹可以继续老师的项目。要试运行内置的 Flask 问候页，点「体验示例」。
3. 在底部选择入口脚本，按 F5 运行。右侧「问 AI」中的「整个项目」支持跨文件提问与修改。使用 AI 前，在设置中配置可访问的模型接口。

## 1.6 的界面变化

长代码支持横向和纵向拖动，普通 AI 回复跟随对话滚动。模型、任务和运行入口等下拉框统一了样式。按 F4 展开，用方向键浏览，Enter 确认，Esc 返回原来的选项。拖动编辑器与 AI 侧栏之间的分隔线可以调宽，双击可恢复默认宽度。

![1.6 工作台中的 Flask 示例、终端输出和 AI 任务下拉框。答疑使用本地模拟接口。](workbench-1.6.png)
