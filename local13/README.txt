红警3 单机视距与自动修理 v1.3 非官方修改版 2026-12-28
来源 https://github.com/brainiackaler/SAGE-Unlocked-Corona/tree/b860f1a98c569a777592360c5d1189f6166445bb/corona
使用 verify/ra3-performance-compat 的 v1.3 安装器与单机扩展。未使用 perf 分支。原作 TheeHorse 与 Corona contributors，GPL v3，见 LICENSE。
改动：去掉帧率设置、调度及独立帧率核心；保留原作视距计算，独立启用开局拉远与自动修理。沿用原包 d3d9.dll 加载器及图标、单机版 RA3Local.ini 和 RA3-Local-Backup。安装器与插件按 Framework 4.8 API 编译。单文件无需附带任何源码。
Windows 下运行 build.cmd 可用 .NET Framework C# 编译器构建。加载器如需重编，可用 32 位 MinGW 运行 loader/build.bat 后复制 d3d9.dll 到本目录再构建。
仅供单机。关闭游戏后安装。原游戏 .game 文件不在写入清单中。若发现其他 d3d9.dll 请勿强行覆盖。还原需用同一单机版安装器。仅经过 Mono 文件操作与 x86 模拟测试，未实机验证。
