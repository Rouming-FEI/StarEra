using System;
using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class ActorViewPoolTests
    {
        private ActorView first, second;
        private ActorViewPool pool;
        [SetUp] public void SetUp()
        {
            first = new GameObject("TemplateOne").AddComponent<ActorView>();
            second = new GameObject("TemplateTwo").AddComponent<ActorView>();
            first.gameObject.SetActive(false); second.gameObject.SetActive(false);
            pool = new ActorViewPool(SceneManager.GetActiveScene(), 2, 5);
        }
        [TearDown] public void TearDown()
        {
            pool.Dispose();
            UnityEngine.Object.Destroy(first.gameObject); UnityEngine.Object.Destroy(second.gameObject);
        }
        [Test] public void ReentryPrefersTheSameLifeAndReturnsHiddenViewInTheOwnerScene()
        {
            var one = pool.Rent(first, 1, 1, 0);
            var two = pool.Rent(first, 2, 1, 0);
            one.gameObject.SetActive(true);
            pool.Return(one, 1); pool.Return(two, 1);
            Assert.That(one.gameObject.activeSelf, Is.False);
            var reused = pool.Rent(first, 1, 1, 2);
            Assert.That(reused, Is.SameAs(one));
            Assert.That(reused.ActorId, Is.EqualTo(1));
            Assert.That(reused.gameObject.activeSelf, Is.False);
            Assert.That(reused.transform.parent, Is.Null);
            Assert.That(reused.gameObject.scene, Is.EqualTo(SceneManager.GetActiveScene()));
            Assert.That(pool.CachedCount, Is.EqualTo(1));
        }
        [Test] public void AnotherTemplateCannotConsumeAnIdleViewButANewLifeCanRebindIt()
        {
            var original = pool.Rent(first, 1, 1, 0);
            pool.Return(original, 0);
            var different = pool.Rent(second, 1, 1, 1);
            Assert.That(different, Is.Not.SameAs(original));
            var next = pool.Rent(first, 7, 2, 1);
            Assert.That(next, Is.SameAs(original));
            Assert.That(next.ActorId, Is.EqualTo(7));
        }
        [UnityTest] public IEnumerator CapacityEvictsTheOldestIdleViewAndExpiryDestroysTheRest()
        {
            var one = pool.Rent(first, 1, 1, 0);
            var two = pool.Rent(first, 2, 1, 0);
            var three = pool.Rent(first, 3, 1, 0);
            pool.Return(one, 0); pool.Return(two, 1); pool.Return(three, 2);
            Assert.That(pool.CachedCount, Is.EqualTo(2));
            yield return null;
            Assert.That(one == null, Is.True);
            pool.Trim(6);
            Assert.That(pool.CachedCount, Is.EqualTo(1));
            yield return null;
            Assert.That(two == null, Is.True);
            Assert.That(three != null, Is.True);
            pool.Trim(7);
            yield return null;
            Assert.That(three == null, Is.True);
        }
        [UnityTest] public IEnumerator ClearDestroysActiveAndIdleObjectsAndAllowsANewConnection()
        {
            var active = pool.Rent(first, 1, 1, 0);
            var idle = pool.Rent(first, 2, 1, 0);
            pool.Return(idle, 0);
            pool.Clear();
            Assert.That(pool.CachedCount, Is.Zero);
            yield return null;
            Assert.That(active == null && idle == null, Is.True);
            var fresh = pool.Rent(first, 1, 1, 1);
            Assert.That(fresh, Is.Not.Null);
        }
        [Test] public void InvalidOwnershipOrTimeCannotDuplicateOrResurrectEntries()
        {
            var view = pool.Rent(first, 1, 1, 2);
            Assert.Throws<ArgumentException>(() => pool.Return(first, 2));
            pool.Return(view, 2);
            Assert.Throws<ArgumentException>(() => pool.Return(view, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => pool.Trim(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => pool.Trim(double.NaN));
            Assert.That(pool.CachedCount, Is.EqualTo(1));
        }
        [Test] public void RebindingClearsThePreviousActorsHitFlash()
        {
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var material = new Material(Shader.Find("HDRP/Lit"));
            try
            {
                material.SetColor("_BaseColor", Color.blue);
                var renderer = body.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                var view = body.AddComponent<ActorView>();
                view.Body = renderer;
                view.Bind(1);
                view.Receive(new CombatEvent { Kind = CombatEventKind.Hit, Target = 1 });
                view.ApplyFeedback(new ActorState { Id = 1 }, 0);
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                Assert.That(block.GetColor("_BaseColor"), Is.EqualTo(Color.white));
                view.Bind(2);
                view.ApplyFeedback(new ActorState { Id = 2 }, 0);
                renderer.GetPropertyBlock(block);
                Assert.That(block.GetColor("_BaseColor"), Is.EqualTo(Color.blue));
            }
            finally { UnityEngine.Object.Destroy(body); UnityEngine.Object.Destroy(material); }
        }
    }
}
