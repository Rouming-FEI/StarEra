using System;
using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Jobs;

namespace StarEra.Client
{
    public sealed class ActorPoseBatch : IDisposable
    {
        private NativeArray<ActorState> states;
        private NativeArray<int> indices;
        private NativeArray<byte> executionMode;
        private TransformAccessArray transforms;
        private readonly List<Transform> roots = new List<Transform>();
        private JobHandle pending;
        private bool hasPending, disposed;
        private int largestIndex = -1;
        private static readonly ProfilerMarker CopyMarker = new ProfilerMarker("StarEra.Pose.CopyReference");
        private static readonly ProfilerMarker ScheduleMarker = new ProfilerMarker("StarEra.Pose.Schedule");
        private static readonly ProfilerMarker WaitMarker = new ProfilerMarker("StarEra.Pose.Wait");
        public ActorPoseBatch(int capacity)
        {
            if (capacity < 1 || capacity > 1024) throw new ArgumentOutOfRangeException(nameof(capacity));
            try
            {
                roots.Capacity = capacity;
                states = new NativeArray<ActorState>(capacity, Allocator.Persistent);
                indices = new NativeArray<int>(capacity, Allocator.Persistent);
                executionMode = new NativeArray<byte>(1, Allocator.Persistent);
                transforms = new TransformAccessArray(capacity);
            }
            catch { Dispose(); throw; }
        }
        public NativeArray<ActorState> States { get { CheckAlive(); return states; } }
        public int Count => roots.Count;
        public bool BurstActive { get; private set; }

        public void Bind(int actorId, Transform target)
        {
            CheckIdle();
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.parent != null) throw new ArgumentException("Pose targets must be independent roots.", nameof(target));
            if (actorId < 1 || actorId > states.Length) throw new ArgumentOutOfRangeException(nameof(actorId));
            if (Count == states.Length) throw new InvalidOperationException("Pose binding capacity reached.");
            for (int index = 0; index < Count; index++)
                if (indices[index] == actorId - 1 || roots[index] == target)
                    throw new ArgumentException("Duplicate actor ID or transform.", nameof(target));
            transforms.Add(target);
            indices[Count] = actorId - 1;
            roots.Add(target);
            largestIndex = Math.Max(largestIndex, actorId - 1);
        }

        public void CopyReference(IReadOnlyList<ActorState> actors)
        {
            CheckIdle();
            if (actors == null) throw new ArgumentNullException(nameof(actors));
            if (actors.Count > states.Length) throw new ArgumentOutOfRangeException(nameof(actors));
            for (int index = 0; index < actors.Count; index++)
                if (actors[index].Id != index + 1) throw new ArgumentException("Actor states must use stable ID order.", nameof(actors));
            using (CopyMarker.Auto())
                for (int index = 0; index < actors.Count; index++) states[index] = actors[index];
        }

        public JobHandle Schedule(int actorCount, float alpha, JobHandle dependency = default)
        {
            CheckIdle();
            // Retain an already scheduled copy even if pose validation or scheduling fails.
            pending = dependency;
            hasPending = !pending.Equals(default(JobHandle));
            if (actorCount < 0 || actorCount > states.Length || largestIndex >= actorCount)
                throw new ArgumentOutOfRangeException(nameof(actorCount));
            if (float.IsNaN(alpha) || float.IsInfinity(alpha) || alpha < 0 || alpha > 1)
                throw new ArgumentOutOfRangeException(nameof(alpha));
            if (Count == 0) return pending;
            using (ScheduleMarker.Auto())
                pending = new ActorPoseJob { States = states, ActorIndices = indices,
                    ExecutionMode = executionMode, Alpha = alpha }.Schedule(transforms, pending);
            hasPending = true;
            return pending;
        }

        public void Complete()
        {
            CheckAlive();
            if (!hasPending) return;
            using (WaitMarker.Auto()) pending.Complete();
            pending = default;
            hasPending = false;
            BurstActive = Count > 0 && executionMode[0] == 1;
        }

        private void CheckAlive()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ActorPoseBatch));
        }
        private void CheckIdle()
        {
            CheckAlive();
            if (hasPending) throw new InvalidOperationException("Complete the current pose batch first.");
        }
        public void Dispose()
        {
            if (disposed) return;
            Complete();
            disposed = true;
            if (transforms.isCreated) transforms.Dispose();
            if (states.IsCreated) states.Dispose();
            if (indices.IsCreated) indices.Dispose();
            if (executionMode.IsCreated) executionMode.Dispose();
            roots.Clear();
        }
    }
}
