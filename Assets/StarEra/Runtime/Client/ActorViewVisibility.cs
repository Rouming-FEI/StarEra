using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarEra.Client
{
    // Remains enabled when only the simulation controller is disabled.
    [DefaultExecutionOrder(-90)]
    public sealed class ActorViewVisibility : MonoBehaviour
    {
        private IReadOnlyList<ActorView> views;
        private Action completeFrame;
        private readonly List<bool> activeBeforeDisable = new List<bool>(64);

        internal void Initialize(IReadOnlyList<ActorView> ownedViews, Action complete)
        {
            views = ownedViews ?? throw new ArgumentNullException(nameof(ownedViews));
            completeFrame = complete ?? throw new ArgumentNullException(nameof(complete));
        }

        private void OnDisable()
        {
            if (gameObject.activeInHierarchy || views == null || activeBeforeDisable.Count != 0) return;
            completeFrame?.Invoke();
            foreach (var view in views)
            {
                activeBeforeDisable.Add(view != null && view.gameObject.activeSelf);
                if (view != null) view.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (views != null)
                for (int index = 0; index < Math.Min(views.Count, activeBeforeDisable.Count); index++)
                    if (views[index] != null) views[index].gameObject.SetActive(activeBeforeDisable[index]);
            activeBeforeDisable.Clear();
        }

        internal void Release()
        {
            completeFrame = null;
            views = null;
            activeBeforeDisable.Clear();
        }
    }
}
