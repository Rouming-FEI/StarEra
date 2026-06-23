using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace StarEra.Client
{
    public sealed class GameExit : MonoBehaviour
    {
        private static bool closing, allowed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState() { closing = allowed = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (!Application.isEditor) Application.wantsToQuit += OnQuitRequested;
        }

        private static bool OnQuitRequested()
        {
            if (allowed) return true;
            Request();
            return false;
        }

        public static void Request(int exitCode = 0)
        {
            if (Application.isEditor || closing) return;
            closing = true;
            var host = new GameObject("GameExit").AddComponent<GameExit>();
            DontDestroyOnLoad(host.gameObject);
            host.StartCoroutine(host.Close(exitCode));
        }

        private IEnumerator Close(int exitCode)
        {
            foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None)) light.gameObject.SetActive(false);
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None)) camera.gameObject.SetActive(false);
            QualitySettings.renderPipeline = null;
            GraphicsSettings.defaultRenderPipeline = null;
            // 等待正常的管线切换完成 HDRP 清理，再结束进程。
            yield return null;
            allowed = true;
            Debug.Log("[StarEra.Exit] rendering stopped; code=" + exitCode);
            Application.Quit(exitCode);
        }
    }
}
