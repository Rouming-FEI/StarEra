using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class ActorPoseTests
    {
        private GameObject root;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (root != null) Object.Destroy(root);
            yield return null;
        }

        [Test]
        public void FeedbackCannotOverwriteTheRootPoseEvenWithARootRenderer()
        {
            root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var view = root.AddComponent<ActorView>();
            view.Body = root.GetComponent<Renderer>();
            view.Weapon = root.transform;
            root.transform.SetPositionAndRotation(new Vector3(50, 1, 60), Quaternion.Euler(0, 60, 0));
            var state = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            state.Action = ActionKind.Dead;
            state.Health = 0;
            view.ApplyFeedback(state, 10);
            Assert.That(root.transform.position, Is.EqualTo(new Vector3(50, 1, 60)));
            Assert.That(Quaternion.Angle(root.transform.rotation, Quaternion.Euler(0, 60, 0)), Is.LessThan(0.001f));
        }
    }
}
