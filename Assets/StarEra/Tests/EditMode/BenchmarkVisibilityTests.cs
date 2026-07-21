using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Benchmark;
using UnityEngine;

namespace StarEra.Tests
{
    public class BenchmarkVisibilityTests
    {
        private Camera camera;
        private ActorView view;
        private BenchmarkVisibility visibility;

        [SetUp]
        public void SetUp()
        {
            camera = new GameObject("VisibilityCamera").AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5;
            camera.aspect = 1;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 100;
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            view = body.AddComponent<ActorView>();
            view.Body = body.GetComponent<Renderer>();
            view.transform.position = new Vector3(0, 0, 10);
            visibility = new BenchmarkVisibility(camera, new[] { view });
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(view.gameObject);
            Object.DestroyImmediate(camera.gameObject);
        }

        [Test]
        public void CountsFullBoundsAndKeepsPartiallyClippedBodiesSeparate()
        {
            AssertCounts(1, 1, 1);
            view.transform.position = new Vector3(4.8f, 0, 10);
            AssertCounts(1, 1, 0);
            view.transform.position = new Vector3(7, 0, 10);
            AssertCounts(1, 0, 0);
            view.transform.position = new Vector3(0, 0, -10);
            AssertCounts(1, 0, 0);
        }

        [Test]
        public void EligibilityUsesTheSpecifiedCameraAndRendererState()
        {
            view.gameObject.layer = 5;
            camera.cullingMask = ~(1 << 5);
            AssertCounts(0, 0, 0);
            camera.cullingMask = -1;
            view.Body.forceRenderingOff = true;
            AssertCounts(0, 0, 0);
            view.Body.forceRenderingOff = false;
            view.Body.enabled = false;
            AssertCounts(0, 0, 0);
            view.Body.enabled = true;
            view.gameObject.SetActive(false);
            AssertCounts(0, 0, 0);
        }

        private void AssertCounts(int eligible, int frustum, int full)
        {
            var count = visibility.Count();
            Assert.That(count.Views, Is.EqualTo(1));
            Assert.That(count.Eligible, Is.EqualTo(eligible));
            Assert.That(count.Frustum, Is.EqualTo(frustum));
            Assert.That(count.FullViewport, Is.EqualTo(full));
        }
    }
}
