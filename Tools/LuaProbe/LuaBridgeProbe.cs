using System;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;
using XLua;

namespace StarEra.XluaProbe
{
    [Serializable] public sealed class ProbeReport
    {
        public bool passed, generatedWrapper, generatedDelegate, disposed;
        public string label, luaVersion, backend, unity;
    }
    public static class LuaBridgeProbe
    {
        public static ProbeReport Execute(string folder, string expected)
        {
            var report = new ProbeReport { unity = Application.unityVersion };
#if ENABLE_IL2CPP
            report.backend = "IL2CPP";
#else
            report.backend = "Mono";
#endif
            using (var env = new LuaEnv())
            {
                env.AddLoader((ref string name) => name == "ui" ? File.ReadAllBytes(Path.Combine(folder, "ui.lua")) : null);
                env.Global.Set("api", new ProbeApi());
                env.DoString("local ui = require 'ui'; function label(hp) return ui.title(api, hp) end");
                report.label = ReadLabel(env);
                report.luaVersion = (string)env.DoString("return _VERSION")[0];
                report.generatedWrapper = typeof(ProbeApi).Assembly.GetType("XLua.CSObjectWrap.StarEraXluaProbeProbeApiWrap") != null;
                report.generatedDelegate = DelegateBridge.Gen_Flag;
                env.DoString("label = nil; api = nil");
                env.FullGc(); GC.Collect(); GC.WaitForPendingFinalizers(); env.Tick();
            }
            report.disposed = true;
            report.passed = report.label == expected && report.luaVersion == "Lua 5.3" && report.generatedWrapper && report.generatedDelegate;
            if (!report.passed) throw new InvalidOperationException("Bridge result mismatch: " + JsonUtility.ToJson(report));
            return report;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadLabel(LuaEnv env)
        {
            LabelBuilder format = env.Global.Get<LabelBuilder>("label");
            return format(73);
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            try
            {
                string folder = null, expected = null;
                var args = Environment.GetCommandLineArgs();
                for (int index = 0; index < args.Length - 1; index++)
                { if (args[index] == "--scripts") folder = args[index + 1]; if (args[index] == "--expected") expected = args[index + 1]; }
                if (folder == null || expected == null) throw new ArgumentException("Probe requires scripts and expected label.");
                Debug.Log("[StarEra.XluaProbe] RESULT " + JsonUtility.ToJson(Execute(folder, expected)));
                Application.Quit(0);
            }
            catch (Exception error) { Debug.LogException(error); Application.Quit(2); }
        }
    }
}
