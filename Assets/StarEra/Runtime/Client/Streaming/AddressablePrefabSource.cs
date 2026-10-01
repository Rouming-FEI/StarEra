using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace StarEra.Client.Streaming
{
    public sealed class AddressablePrefabSource : IAssetLoadSource<GameObject>
    {
        public int ActiveHandles { get; private set; }
        public int Started { get; private set; }
        public int Released { get; private set; }
        private sealed class Operation : IAssetLoadOperation<GameObject>
        {
            private readonly AddressablePrefabSource owner;
            private AsyncOperationHandle<GameObject> handle;
            private bool disposed;
            public Operation(AddressablePrefabSource owner, AsyncOperationHandle<GameObject> handle)
            { this.owner = owner; this.handle = handle; }
            public bool IsDone => !disposed && handle.IsDone;
            public GameObject Result => !disposed && handle.Status == AsyncOperationStatus.Succeeded ? handle.Result : null;
            public string Error => !disposed && handle.Status == AsyncOperationStatus.Failed
                ? handle.OperationException?.Message ?? "Addressables load failed." : null;
            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try { if (handle.IsValid()) Addressables.Release(handle); }
                finally { owner.ActiveHandles--; owner.Released++; handle = default; }
            }
        }
        public IAssetLoadOperation<GameObject> Start(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Asset address is required.", nameof(key));
            var handle = Addressables.LoadAssetAsync<GameObject>(key);
            ActiveHandles++; Started++;
            return new Operation(this, handle);
        }
    }
}
