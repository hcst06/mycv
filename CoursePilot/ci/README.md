# 用手机触发 CoursePilot Windows 构建

工作流名称：**CoursePilot Windows portable build**。入口文件位于仓库根目录的 [`.github/workflows/coursepilot-windows.yml`](../../.github/workflows/coursepilot-windows.yml)。它在 GitHub 的 `windows-2022` 运行器上完成 EXE 编译、两套 Python 环境组装、回归测试、ZIP 打包、SHA-256 校验和构建产物上传，只接受手动触发。

本方案依据 [CoursePilot/AGENTS.md](../AGENTS.md) 和 2026 年 12 月 2 日的 1.6 源码编写。基线标签为 `coursepilot-v1.6`，核对的提交为 `0a2d0c01060b3ec8f0a0ee637f1f84a6c62f9ac1`。原有 `源码/build.ps1`、`源码/tests/run.ps1`、`源码/runtime/build_runtime.py` 保持原样；CI 辅助脚本放在本目录。

## 一、第一次启用：先审阅分支，再注册工作流

本次改动在独立分支准备，没有直接修改主分支，也没有更新现有标签或 Release。构建工作流只上传 Actions 产物，不会创建、删除或覆盖 1.6 发布版本。

GitHub 的正常网页手动运行入口有一个前提：**工作流文件必须先存在于仓库默认分支**。因此，把一个全新的 `workflow_dispatch` 工作流放在功能分支上，并不等于手机上立刻能看到可用的 **Run workflow** 按钮。[GitHub 手动运行文档](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)说明了这一要求。

首次使用按以下顺序操作：

1. 在 GitHub 打开[本次独立分支的文件差异](https://github.com/hcst06/mycv/compare/main...ci/coursepilot-windows-manual-20261204)，确认只增加所需 CI 文件。
2. 手机网页中点击 **Create pull request**，核对 `base: main`、`compare: ci/coursepilot-windows-manual-20261204`，提交后按仓库的正常审阅、合并流程，把这些文件合入默认分支。这里是启用步骤说明，不表示本次已经创建 PR 或执行合并。
3. 进入仓库 **Actions**，打开 **CoursePilot Windows portable build**。
4. 按下一节手动启动。此后可以在 **Branch** 中选择含有这套工作流和辅助脚本的其他分支。

如果当前阶段要求默认分支完全不变，就先保留独立分支供审阅；不要把“尚未注册”误判为 YAML 构建失败，也不要为了显示按钮而改动仓库默认分支设置。此工作流没有附加 `push`、定时或 Release 触发器。

## 二、手机上的操作方法

在手机 Chrome 等浏览器打开并登录 [hcst06/mycv](https://github.com/hcst06/mycv)，使用有仓库写入权限的账号。

1. 打开 [Actions](https://github.com/hcst06/mycv/actions)，选择 **CoursePilot Windows portable build**。
2. 点击 **Run workflow**。小屏布局看不到按钮时，可以横屏或启用浏览器的“桌面版网站”。
3. 选择 **Branch**，然后填写下面两个输入；第一次重建 1.6 保留默认值即可。
4. 再点击 **Run workflow**。刷新后打开新出现的运行记录，可查看每一步日志。
5. 所有必需步骤成功后，在运行记录的 **Summary → Artifacts** 下载 `CoursePilot-Windows-<run_id>-<run_attempt>`。
6. 下载失败排查材料时，选择同一次运行的诊断产物。失败时可能只有诊断产物，没有可用软件包。

| 选项 | 默认值 | 控制的内容 |
|---|---|---|
| **Branch** | GitHub 页面当前所选分支 | 使用哪份工作流及 `CoursePilot/ci/` 自动化脚本 |
| `source_ref` | `coursepilot-v1.6` | 编译本仓库哪个分支、标签或完整提交 SHA 中的 CoursePilot 源码 |
| `package_label` | `1.6-ci` | 输出文件名中的 ASCII 标签，不改软件 `AssemblyVersion`、界面版本号或 Git 标签 |

**Branch 与 source_ref 是两回事。** 例如，在新的 CI 分支运行工作流，同时保留 `source_ref=coursepilot-v1.6`，使用的是新自动化脚本和原版 1.6 源码。把 `source_ref` 清空，则编译本次选定工作流提交的源码；要验证下一版代码，可以填写对应开发分支名。需要精确复现源码时，填写完整提交 SHA。

工作流分别检出自动化文件和待编译源码，并记录两者的实际完整提交 SHA。分支名和标签便于选择，但构建记录中的 SHA 才能明确指出本次究竟用了哪份内容。输入只用于同一个仓库，不接受另一个仓库地址。

`package_label` 使用简单 ASCII 字母、数字、点、下划线或连字符，例如 `1.6-ci`、`1.6-classroom-test`；不要输入路径。每次运行还会使用运行 ID 和重试序号区分产物。点击 **Re-run jobs** 后，同一运行的新尝试也不会与前一次产物重名。

构建开始后，手机不需要一直保持页面打开；计算任务在 GitHub 的运行器中执行。手机负责发起、查看和下载，EXE 仍需要在 Windows 电脑上运行。

## 三、云端具体执行什么

| 阶段 | 工作内容 | 失败时的处理 |
|---|---|---|
| 检出与预检 | 记录自动化和源码 SHA，检查目录、编译器、参考程序集及输入 | 停止后续构建，保留已有日志 |
| C# 5 检查与 EXE 编译 | 使用系统 .NET Framework 编译器，执行 C# 5 语法检查，并调用原 `build.ps1` | 编译错误使运行失败，不上传成功包 |
| Python 环境组装 | 调用原 `runtime/build_runtime.py`，按 `wheels.lock.json` 下载、核对哈希、解包并运行烟雾测试 | 下载、哈希或烟雾测试失败即停止 |
| 包内环境预检 | 确认 modern、legacy 两个解释器均存在，并检查测试宿主的系统与位数；版本、解释器位数和依赖已由上一阶段烟雾测试核对 | 不允许缺少一套后退回运行器本机 Python |
| 回归测试 | 调用原 `tests/run.ps1`，使用刚组装的 `dist/runtime/` | 任一程序返回失败则不生成成功产物 |
| 打包与完整性校验 | 生成完整 ZIP、逐文件 SHA-256 清单、构建信息及外部 ZIP 校验文件 | 文件缺失或校验不一致即失败 |
| 上传 | 上传软件包、校验文件和构建元数据；另行上传已有诊断日志 | 上传失败也会显示失败，不能把本地生成等同于交付成功 |

构建编排使用 `setup-python` 提供的 **Python 3.12.10 x64**。它只是运行构建脚本的工具，不会被当成软件包的 Python 环境。真正交付的是原锁文件规定的两套可移植环境：

| 包内路径 | Python | Flask | 用途 |
|---|---|---|---|
| `runtime/modern/python.exe` | 3.12.10 x64 | 3.1.3 | 按应用现有选择规则供 Windows 10/11 等适用环境使用 |
| `runtime/legacy/python.exe` | 3.8.10 x86 | 3.0.3 | Windows 7 等旧机房环境的验收对象 |

两套环境均按项目锁文件包含 Flask-SQLAlchemy、SQLite 和 Waitress。源码中的 `源码/runtime/` 保存构建脚本和依赖锁文件；软件包根目录的 `runtime/` 保存实际解释器，二者用途不同。

原测试入口包含 **15 个回归测试程序**。其中 13 个执行一次，`PythonSessionTests` 和 `EnvironmentTests` 分别在 modern、legacy 下执行一次，因此在这台 x64 Windows 运行器上，完整一轮为 **17 次测试程序执行**。这不表示有 17 个独立测试程序，也不等于所有内部断言的数量。

| 测试程序 | 主要覆盖内容 |
|---|---|
| `Smoke` | 基础接口与本地模拟模型 |
| `CompletionTests`、`CompletionEditorTests` | 补全、编辑器应用建议及撤销 |
| `EditorScrollTests`、`HtmlTagTests`、`NoteReaderTests` | 滚动、HTML 标签与讲义读取 |
| `DraftStoreTests`、`FileManagerTests` | 草稿与文件管理 |
| `ProjectContextTests`、`ProjectChangesTests` | 项目上下文与批量修改 |
| `AiPermissionsTests`、`PermissionWorkflowTests` | AI 权限与权限工作流；单文件权限用例编入后者 |
| `ProjectWorkflowTests` | 窗口及项目工作流 |
| `PythonSessionTests`、`EnvironmentTests` | Python 会话与运行环境选择，各执行两次 |

校验先确认两套包内解释器，再执行原入口，避免它在环境缺失时尝试运行器的 PATH Python。日志应同时体现 modern 和 legacy 的执行结果，不能只看到一个 `python --version` 就宣称双环境验证完成。

## 四、下载内容与 SHA-256 校验

成功产物保留 **30 天**，实际可用时间还受仓库策略和运行记录是否被删除影响。需要长期留存的测试包应在到期前下载。[下载产物需要登录 GitHub 并具有仓库读取权限](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/download-workflow-artifacts)。

本工作流使用普通归档上传，所以下载时有两层 ZIP：

1. **外层 ZIP** 是 GitHub Actions 的产物容器，解压后能看到真正的软件 ZIP、对应的 `.sha256` 校验文件和构建元数据。
2. **内层 ZIP** 是 CoursePilot 可移植完整包。先核对这个 ZIP 的 SHA-256，再解压它运行软件。

可移植包根目录包含：

| 路径 | 内容 |
|---|---|
| `研码课程助手.exe` | 本次编译的 AnyCPU 程序 |
| `使用说明.txt` | 选定源码版本的使用说明 |
| `源码/` | 本次构建对应的源码、原构建脚本及测试 |
| `runtime/modern/`、`runtime/legacy/` | 两套可移植 Python 环境 |
| `AGENTS.md` | 对应源码版本的交接说明 |
| `BUILD-INFO.json` | 本次构建的来源、工具环境和验证边界等信息 |
| `SHA256SUMS.txt` | 包内文件的 SHA-256 清单；清单自身不包含在自身哈希中 |

不要仅复制 EXE：运行时目录应与 EXE 放在同一级。也不要在手机上把外层 ZIP 的 SHA-256 与内层软件 ZIP 的 `.sha256` 比较，两者是不同文件。GitHub 显示的 artifact digest 也属于上传的产物，不自动等同于内层软件 ZIP 的校验值。

### Windows 7 校验

在命令提示符中进入解压外层 ZIP 的目录，把下列示例替换成实际软件 ZIP 文件名：

```bat
certutil -hashfile "CoursePilot-实际软件包文件名.zip" SHA256
```

将输出的 64 位十六进制摘要与同目录对应 `.sha256` 文件比较，忽略显示时插入的空格和字母大小写。完全一致后，再解压软件 ZIP。

### Windows 10/11 或较新 PowerShell 校验

```powershell
$package = Get-Item -LiteralPath '.\CoursePilot-实际软件包文件名.zip'
Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256
Get-Content -LiteralPath ($package.FullName + '.sha256')
```

SHA-256 用于核对完整性，**不等于数字签名或软件发布者身份认证**。此外，即便源码和依赖锁相同，编译器、运行器补丁、生成时间等因素也可能改变 ZIP 或 EXE 字节；本方案记录来源并验证本次产物，没有承诺重新构建与原版 1.6 发布包逐字节相同。`AGENTS.md` 中原版发布包的哈希属于那次发布，不能用来校验本次新构建。

## 五、C# 5、.NET Framework 与 Windows 7 的边界

代码继续使用 **C# 5**，EXE 保持 **.NET Framework** 应用。本方案使用 .NET Framework 4.8 参考程序集作为明确的构建基线，符合原交接文档指定的完整版 .NET Framework 4.8 开发环境。

语言版本与框架 API 是两个不同条件：**C# 5 语法检查通过，不表示能在任意 .NET Framework 4.0、4.5、4.6 安装环境上运行。** 如果以后要承诺更低框架版本，需要换成对应参考程序集，并重新执行目标环境测试；不能只看 `v4.0.30319` 目录名就作出兼容性结论。[微软语言版本说明](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/feature-version-errors)与[框架系统要求](https://learn.microsoft.com/en-us/dotnet/framework/get-started/system-requirements)分别描述这两方面。

| 验证环境 | 可以确认 | 仍需另行确认 |
|---|---|---|
| GitHub `windows-2022` | 该云端环境中的编译、15 个程序的 17 次执行、两套运行时烟雾测试、打包和哈希 | Windows 7 装载、旧系统 DLL、机房显示与真实账户权限、校园网接口 |
| Windows 7 SP1 真机 | 安装完整版 .NET Framework 4.8 后，EXE 和 legacy 环境的实际使用情况 | 其他未测位数、机器及系统补丁组合 |
| Windows 10/11 真机 | modern 与 legacy 的选择、运行和交互情况 | 其他设备或网络环境的实际表现 |

Python 官方文档明确指出，Windows 7 应使用 Python 3.8；**modern 的 Python 3.12 不能当作 Windows 7 验收对象**。[Python Windows 平台说明](https://docs.python.org/3.12/using/windows.html)。微软列出的 Windows 7 SP1 可安装框架为 4.8，不能把 4.8.1 当成相同的 Win7 前提。

首次云端运行前，仅能声明已做代码与配置的静态检查，不能声明 EXE 已在 Windows 运行器编译成功、全部回归已通过或产物已上传。首次绿色运行后，也只能增加“该次云端验证通过”的结论；Windows 7 真机验收仍需下节记录。

本次提交前已完成 `actionlint 1.7.12` 工作流检查、PowerShell 语法解析、原生退出码与异常传播验证，以及 `test_package.py` 的 **10 个打包单元测试**。这些打包测试使用临时 Git 仓库和模拟二进制文件，验证目录结构、哈希、来源记录、错误拒绝和不覆盖输出；它们与原有 15 个 Windows 回归程序是两组不同的测试，不代表已经执行 Windows 构建。

维护 CI 脚本时，可以在已有 Python 的开发环境运行 `python -B -m unittest discover -s CoursePilot/ci -p test_package.py -v`。修改原回归程序的完成提示或增减测试程序时，也要同步更新 `Build.ps1` 中的完成标记及执行数量检查，避免把不完整日志记成全量通过。

## 六、Windows 7 真机验收清单

使用**普通学生账户**，将本次内层 ZIP 解压到一个新的、可写的目录，例如 `C:\课堂项目\研码 测试\`。记录操作系统版本及位数、.NET Framework 版本、软件 ZIP SHA-256、源码 SHA、运行 ID、验收人和日期。若要宣称 Windows 7 x86 与 x64 都可用，分别验收并保留记录。

| 项目 | 操作与通过条件 |
|---|---|
| 启动与依赖 | Windows 7 SP1、完整版 .NET Framework 4.8 下打开 EXE；无缺 DLL、入口点或框架错误，不依赖管理员启动 |
| legacy 环境 | 在包目录执行 `runtime\legacy\python.exe -V`，确认 3.8.10；应用选择包内 legacy，未误选 modern 或本机 PATH Python |
| 离线课堂流程 | 断开外网，从“打开项目文件夹”新建空目录，再新建 `app.py`，保存、F5 运行、停止、再次运行；基本编辑与运行无需登录模型服务 |
| Flask 与数据库 | 运行内置 Flask 示例；验证本机页面、SQLite 读写和实际课程需要的 Flask-SQLAlchemy、Waitress 行为 |
| 输入、停止与重启 | 验证标准输入、长时间运行程序、Flask 启停；停止后不遗留相关 Python 子进程，端口释放后能立即再次启动 |
| 环境偏好与回退 | 验证项目环境偏好保存、重开后的选择和缺失环境时的提示；在临时副本测试，避免修改既有发布包 |
| 中文、空格与移动 | 在含中文和空格的路径下编辑、保存、运行；关闭软件后移动完整目录再打开，运行时仍能被找到 |
| 小屏与键盘 | 缩小窗口检查约 800×550 的布局、项目树收起、回到工作区、滚动条；F4、方向键、Enter、Esc 能操作下拉框 |
| 草稿保护 | 验证未保存草稿恢复；F5 的“保存并运行”“运行磁盘版本并保留草稿”“取消”分别正确；外部文件变化不会覆盖草稿 |
| 撤销与文件操作 | 新建、重命名、删除与恢复符合交接说明；HTML 标签闭合、补全接受与整次撤销正常 |
| AI 四档权限 | 连接真实模型后验证只读、默认审核、自动审核、完整访问；权限只限制 AI，学生手工保存与 F5 保持可用 |
| 请求期间收紧权限 | 请求未完成时收紧权限，再切回宽松模式，旧请求不获得新增写入权限；代码或新增文件按规则进入审阅 |
| 校园网络与凭据 | 在实际校园网导入使用者自己的配置，验证答疑、Tab 补全、取消、错误提示及重开软件后的本机凭据读取 |

联网项目另做一轮，记录校园网真实接口的结果。CI 使用本地模拟接口，不导入个人配置、API 密钥或 Windows DPAPI 凭据；真实配置应由使用者在自己的 Windows 账户中导入。不要把凭据复制进仓库或构建产物。

Windows 10/11 还应分别验证包内 modern 和 legacy，尤其是环境切换后 Flask 运行、停止进程树、项目偏好和草稿行为。完成后将“云端通过”和“各系统真机通过”分开记录，注明未覆盖的项目。

## 七、失败时从哪里看

| 现象 | 优先检查 |
|---|---|
| 没有 **Run workflow** | 文件是否已进入默认分支、Actions 是否启用、账号是否有写入权限，以及当前页面是否选中了正确工作流 |
| 检出失败 | `source_ref` 是否为本仓库真实存在的分支、标签或完整 SHA；不要填 GitHub 网页 URL |
| C# 编译失败 | 对应日志中的首个编译错误、C# 5 限制、4.8 参考程序集和源码目录完整性 |
| Python 下载或哈希失败 | 锁文件指定 URL 与下载内容是否一致；不要删除校验或直接改成“安装最新版” |
| 只出现一套 Python | 查看环境预检和原测试日志；完整包要求 modern、legacy 均存在，不能接受 PATH 回退作为替代 |
| 测试失败或超时 | 下载同一次运行的诊断产物，定位首个失败程序；记录完整源码 SHA 与运行链接 |
| 没有软件产物 | 先看是否构建或测试失败，再看上传步骤；不把日志产物误当成完整软件包 |
| 下载链接失效 | 确认已登录，检查 30 天保留期及运行记录是否仍存在 |

工作流没有自动写回仓库或发布 Release 的步骤；需要正式发布时，应在云端结果和目标机验收都明确后，另走发布流程。

## 官方参考

- [手动运行工作流与默认分支要求](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
- [GitHub 托管运行器](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)
- [Windows Server 2022 运行器软件清单](https://github.com/actions/runner-images/blob/main/images/windows/Windows2022-Readme.md)
- [上传产物的输入、保留期与归档行为](https://github.com/actions/upload-artifact)
- [下载构建产物](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/download-workflow-artifacts)
- [C# 语言版本与功能限制](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-messages/feature-version-errors)
- [.NET Framework 系统要求](https://learn.microsoft.com/en-us/dotnet/framework/get-started/system-requirements)
- [Python 3.12 的 Windows 平台要求](https://docs.python.org/3.12/using/windows.html)
