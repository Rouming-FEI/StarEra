using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using StarEra.Updates;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.ResourceManagement.AsyncOperations;
namespace StarEra.Lua
{
    internal sealed class StartupResources : IDisposable
    {
        private readonly UpdateSelection selection;
        private ContentSnapshot lease;
        private Func<IResourceLocation, string> original;
        private readonly List<IResourceLocator> locators = new List<IResourceLocator>();
        private bool changed;
        public Exception Failure { get; private set; }
        internal StartupResources(UpdateSelection selection) => this.selection = selection;
        internal IEnumerator Load()
        {
            var load = LoadCore();
            while (true)
            {
                bool next = false; object step = null;
                try { next = load.MoveNext(); if (next) step = load.Current; }
                catch (Exception error) { Failure = error; }
                if (!next || Failure != null) break;
                yield return step;
            }
            (load as IDisposable)?.Dispose();
        }
        private IEnumerator LoadCore()
        {
            var initialize = Addressables.InitializeAsync(false);
            yield return initialize;
            try
            {
                if (initialize.Status != AsyncOperationStatus.Succeeded) throw new IOException("Addressables initialization failed.", initialize.OperationException);
            }
            finally { if (initialize.IsValid()) Addressables.Release(initialize); }
            if (selection.ContentDirectory == null) yield break;
            lease = ContentSnapshot.Open(selection.ContentDirectory);
            if (lease.Identity != selection.Resources) throw new IOException("Selected content changed before activation.");
            foreach (var locator in Addressables.ResourceLocators) locators.Add(locator);
            original = Addressables.InternalIdTransformFunc; changed = true;
            var bundles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string relative in lease.Paths)
                if (relative.EndsWith(".bundle", StringComparison.Ordinal))
                    bundles.Add(Path.GetFileName(relative), Path.Combine(selection.ContentDirectory, relative));
            Addressables.InternalIdTransformFunc = location =>
            {
                if (!(location.Data is AssetBundleRequestOptions)) return original == null ? location.InternalId : original(location);
                if (!bundles.TryGetValue(Path.GetFileName(location.InternalId), out string path))
                    throw new IOException("Catalog requested an unsigned bundle.");
                return path;
            };
            var catalog = Addressables.LoadContentCatalogAsync(Path.Combine(selection.ContentDirectory, "catalog.bin"), false, selection.Id);
            yield return catalog;
            try
            {
                if (catalog.Status != AsyncOperationStatus.Succeeded) throw new IOException("Signed catalog could not load.", catalog.OperationException);
                var selected = catalog.Result;
                Addressables.ClearResourceLocators(); Addressables.AddResourceLocator(selected);
            }
            finally { if (catalog.IsValid()) Addressables.Release(catalog); }
        }
        public void Dispose()
        {
            if (changed)
            {
                Addressables.ClearResourceLocators();
                foreach (var locator in locators) Addressables.AddResourceLocator(locator);
                Addressables.InternalIdTransformFunc = original; changed = false;
            }
            lease?.Dispose(); lease = null;
        }
    }
}
