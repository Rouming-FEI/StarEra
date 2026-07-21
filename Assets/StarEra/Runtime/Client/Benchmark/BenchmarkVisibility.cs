using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarEra.Client.Benchmark
{
    public struct VisibilityCounts
    {
        public int Views, Eligible, Frustum, FullViewport;
    }

    public sealed class BenchmarkVisibility
    {
        private readonly Camera camera;
        private readonly ActorView[] views;
        private readonly Renderer[] bodies;
        private readonly Plane[] planes = new Plane[6];

        public BenchmarkVisibility(Camera camera, IReadOnlyList<ActorView> views)
        {
            this.camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
            if (views == null) throw new ArgumentNullException(nameof(views));
            this.views = new ActorView[views.Count];
            bodies = new Renderer[views.Count];
            for (int index = 0; index < views.Count; index++)
            {
                this.views[index] = views[index];
                bodies[index] = views[index] != null ? views[index].Body : null;
            }
        }

        public VisibilityCounts Count()
        {
            var counts = new VisibilityCounts { Views = views.Length };
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            for (int index = 0; index < bodies.Length; index++)
            {
                var body = bodies[index];
                if (views[index] == null || body == null || !body.enabled || body.forceRenderingOff
                    || !body.gameObject.activeInHierarchy || (camera.cullingMask & (1 << body.gameObject.layer)) == 0)
                    continue;
                counts.Eligible++;
                var bounds = body.bounds;
                if (!GeometryUtility.TestPlanesAABB(planes, bounds)) continue;
                counts.Frustum++;
                bool full = true;
                for (int corner = 0; corner < 8 && full; corner++)
                {
                    var offset = new Vector3((corner & 1) == 0 ? -bounds.extents.x : bounds.extents.x,
                        (corner & 2) == 0 ? -bounds.extents.y : bounds.extents.y,
                        (corner & 4) == 0 ? -bounds.extents.z : bounds.extents.z);
                    var point = camera.WorldToViewportPoint(bounds.center + offset);
                    full = point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1
                        && point.z >= camera.nearClipPlane && point.z <= camera.farClipPlane;
                }
                if (full) counts.FullViewport++;
            }
            return counts;
        }
    }
}
