# xLua 隔离验证

验证Unity6000.3.10f1、Windows x64、Lua5.3、Release IL2CPP及High代码裁剪。工具只在Builds/XluaProbes中新建独立项目，不安装主工程依赖。

```powershell
rtk proxy pwsh -NoProfile -File Tools/LuaProbe/Run-Probe.ps1
```

可用`-RunId <ASCII字母数字或_-，最多80字符>`指定运行目录；已有目录拒绝覆盖。每阶段最多等待1200秒，可用TimeoutSeconds调整，超时终止本次工具启动的进程。

固定来源为Tencent/xLua源码161a6757af2ac30049e9c863534086430a12cb53和v2.1.16_ndkr21b_with_win发布中的普通Lua5.3原生库，不使用LuaJIT。Prepare-Probe.ps1下载并检查两个归档SHA256及成员路径；缓存位于Builds/XluaProbeDownloads。实验保留原源码许可到Evidence/XLua-LICENSE.TXT。

流程依次为生成桥接、Editor双向调用、Release IL2CPP构建、运行v1脚本、进程退出后替换v2脚本再运行。生成文件位于实验的Assets/XLua/Src/Gen，与Core同程序集；ProbeApi同样是实验专用类型，不作为主工程程序集边界设计。

BridgePreserve.xml保留按名称反射发现的XLua.DelegateBridge_Wrap和XLua.InternalGlobals_Gen。缺少这条规则时，即使生成代码和Editor通过，High裁剪Player仍可能找不到桥接类型并失败；没有通过降裁剪绕过。

通过条件：两次原生退出0、Lua版本为5.3、生成wrapper/delegate有效、LuaEnv释放、输出分别为v1:HP 73及v2:HP 73。比较XluaProbe.exe、GameAssembly.dll、xlua.dll和global-metadata.dat四份哈希，确保两次运行未改这些产物。

证据在运行目录Evidence下：dependency-source.json、generate.log、editor-result.json、il2cpp-build.log、build-result.json、native-v1.log、native-v2.log和native-validation.json。产物及第三方代码不提交Git；其他机器需联网并安装相同Unity及Windows IL2CPP支持。

此工具仅证明桥接与启动间外部脚本替换；没有签名清单、可信下载、脚本/Addressables一致激活、失败回滚、主工程UI消费者或CI发布。不要将PASS记为完整M6验收。实际结果及首轮失败见docs/research/xlua-feasibility.md。
