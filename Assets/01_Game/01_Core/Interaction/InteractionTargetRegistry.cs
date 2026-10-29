// Scope: the static provider list. Register in OnEnable, unregister in OnDisable; no Find calls, no per-call alloc.
using UnityEngine;

namespace Zombera.Interaction
{
    public static class InteractionTargetRegistry
    {
        private const int MaxProviders = 32;

        private static readonly IInteractionTargetProvider[] Providers = new IInteractionTargetProvider[MaxProviders];
        private static int _count;
        private static bool _loggedFull;

        public static int Count => _count;

        public static void Register(IInteractionTargetProvider provider)
        {
            if (provider == null) return;

            for (var i = 0; i < _count; i++)
            {
                if (ReferenceEquals(Providers[i], provider)) return;
            }

            if (_count >= MaxProviders)
            {
                if (_loggedFull) return;

                _loggedFull = true;
                Debug.LogWarning("[Interaction] Provider registry is full (" + MaxProviders + "); extra providers are ignored.");
                return;
            }

            Providers[_count] = provider;
            _count++;
        }

        public static void Unregister(IInteractionTargetProvider provider)
        {
            if (provider == null) return;

            for (var i = 0; i < _count; i++)
            {
                if (!ReferenceEquals(Providers[i], provider)) continue;

                for (var j = i; j < _count - 1; j++) Providers[j] = Providers[j + 1];
                _count--;
                Providers[_count] = null;
                return;
            }
        }

        /// <summary>
        ///     Copies the registered providers into <paramref name="destination" />, highest priority first.
        ///     A copy (not the live list) keeps iteration safe while a provider unregisters during resolution.
        /// </summary>
        internal static int CopyByPriority(IInteractionTargetProvider[] destination)
        {
            var copyCount = _count < destination.Length ? _count : destination.Length;
            for (var i = 0; i < copyCount; i++) destination[i] = Providers[i];

            for (var i = 1; i < copyCount; i++)
            {
                var item = destination[i];
                var j = i - 1;
                while (j >= 0 && PriorityOf(destination[j]) < PriorityOf(item))
                {
                    destination[j + 1] = destination[j];
                    j--;
                }

                destination[j + 1] = item;
            }

            return copyCount;
        }

        internal static int PriorityOf(IInteractionTargetProvider provider)
        {
            return provider == null ? int.MinValue : provider.Priority;
        }
    }
}
