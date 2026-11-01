// Perception seam for the guard host. Zombera.Gameplay cannot reference Zombera.AI (AI already references
// Gameplay), so this adapter resolves PerceptionService by name and binds its public members with cached
// delegates. Nothing here allocates per awareness event; registration is rare and may box a float.
using System;
using System.Reflection;
using UnityEngine;
using Zombera.Perception;

namespace Zombera.Characters.Work
{
    internal sealed class PerceptionObserverFeed
    {
        private const string ServiceTypeName = "Zombera.AI.Perception.PerceptionService";
        private const float TypeScanRetrySeconds = 5f;

        private delegate int ObserverIdOfDelegate(Component observer);

        private delegate bool TryGetLastKnownDelegate(int observerId, int targetUnitId, out Vector3 position);

        private delegate float SampleLight01Delegate(Vector3 position);

        private readonly Action<int, int, AwarenessState> _forwardStateChanged;
        private readonly object[] _registerArgs = new object[3];

        private Type _serviceType;
        private float _nextTypeScanAt;
        private Component _service;
        private PropertyInfo _instanceProperty;
        private Func<object> _readInstance;
        private MethodInfo _registerMethod;
        private MethodInfo _unregisterMethod;
        private EventInfo _stateChangedEvent;
        private ObserverIdOfDelegate _observerIdOf;
        private TryGetLastKnownDelegate _tryGetLastKnown;
        private SampleLight01Delegate _sampleLight01;
        private object _lowPriority;
        private object _highPriority;
        private bool _eventBound;
        private bool _contractWarned;

        public PerceptionObserverFeed()
        {
            _forwardStateChanged = ForwardStateChanged;
        }

        /// <summary>Forwarded from the service's own event; the host filters ids it never registered.</summary>
        public event Action<int, int, AwarenessState> StateChanged;

        public bool IsBound => _service != null && _eventBound;

        /// <summary>Increments on every new service instance, so the host re-registers its whole roster.</summary>
        public int Generation { get; private set; }

        public void Attach() => EnsureBound();

        public void Detach()
        {
            UnbindEvent();
            _service = null;
        }

        /// <summary>Resolves the service lazily and re-subscribes when the instance changes or installs late.</summary>
        public void EnsureBound()
        {
            if (!EnsureServiceType() || !EnsureInstance())
            {
                return;
            }

            BindEventForCurrentInstance();
        }

        public int RegisterObserver(Unit unit, bool highPriority, float rangeMeters)
        {
            if (unit == null || _service == null || _registerMethod == null)
            {
                return 0;
            }

            try
            {
                _registerArgs[0] = unit;
                _registerArgs[1] = highPriority ? _highPriority : _lowPriority;
                _registerArgs[2] = rangeMeters;
                _registerMethod.Invoke(_service, _registerArgs);
            }
            catch (Exception exception)
            {
                WarnContractOnce("RegisterObserver", exception);
                return 0;
            }
            finally
            {
                _registerArgs[0] = null;
                _registerArgs[1] = null;
                _registerArgs[2] = null;
            }

            return _observerIdOf != null ? _observerIdOf(unit) : 0;
        }

        public void UnregisterObserver(Unit unit)
        {
            if (unit == null || _service == null || _unregisterMethod == null)
            {
                return;
            }

            try
            {
                _unregisterMethod.Invoke(_service, new object[] { unit });
            }
            catch (Exception exception)
            {
                WarnContractOnce("UnregisterObserver", exception);
            }
        }

        public bool TryGetLastKnown(int observerId, int targetUnitId, out Vector3 position)
        {
            position = Vector3.zero;
            return _tryGetLastKnown != null && _tryGetLastKnown(observerId, targetUnitId, out position);
        }

        public float SampleLight01(Vector3 position) =>
            _sampleLight01 != null ? _sampleLight01(position) : 0f;

        private bool EnsureServiceType()
        {
            if (_serviceType != null)
            {
                return true;
            }

            if (Time.unscaledTime < _nextTypeScanAt)
            {
                return false;
            }

            _nextTypeScanAt = Time.unscaledTime + TypeScanRetrySeconds;
            _serviceType = ResolveServiceType();
            if (_serviceType == null)
            {
                return false;
            }

            try
            {
                return BindContract();
            }
            catch (Exception exception)
            {
                WarnContractOnce("BindContract", exception);
                return false;
            }
        }

        private bool EnsureInstance()
        {
            object instance = null;
            if (_readInstance != null)
            {
                instance = _readInstance();
            }
            else if (_instanceProperty != null)
            {
                instance = _instanceProperty.GetValue(null);
            }

            var next = instance as Component;
            if (ReferenceEquals(next, _service))
            {
                return _service != null;
            }

            UnbindEvent();
            _service = next;
            if (_service == null)
            {
                return false;
            }

            try
            {
                BindInstanceDelegates();
            }
            catch (Exception exception)
            {
                WarnContractOnce("BindInstanceDelegates", exception);
                return false;
            }

            return true;
        }

        private void BindEventForCurrentInstance()
        {
            if (_eventBound || _service == null || _stateChangedEvent == null)
            {
                return;
            }

            try
            {
                _stateChangedEvent.AddEventHandler(_service, _forwardStateChanged);
                _eventBound = true;
                Generation++;
            }
            catch (Exception exception)
            {
                WarnContractOnce("StateChanged", exception);
            }
        }

        private void UnbindEvent()
        {
            if (!_eventBound || _service == null || _stateChangedEvent == null)
            {
                _eventBound = false;
                return;
            }

            _stateChangedEvent.RemoveEventHandler(_service, _forwardStateChanged);
            _eventBound = false;
        }

        private bool BindContract()
        {
            _instanceProperty = _serviceType.GetProperty(
                "Instance", BindingFlags.Public | BindingFlags.Static);
            if (_instanceProperty != null)
            {
                var getter = _instanceProperty.GetGetMethod();
                if (getter != null)
                {
                    try
                    {
                        _readInstance = (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), getter);
                    }
                    catch (ArgumentException)
                    {
                        // Fall back to PropertyInfo.GetValue(null) in EnsureInstance.
                        _readInstance = null;
                    }
                }
            }

            if (_instanceProperty == null)
            {
                WarnContractOnce("Instance", null);
                return false;
            }

            _stateChangedEvent = _serviceType.GetEvent("StateChanged");
            if (_stateChangedEvent == null)
            {
                WarnContractOnce("StateChanged", null);
                return false;
            }

            _registerMethod = _serviceType.GetMethod("RegisterObserver");
            if (_registerMethod == null)
            {
                WarnContractOnce("RegisterObserver", null);
                return false;
            }

            _unregisterMethod = _serviceType.GetMethod("UnregisterObserver");
            if (_unregisterMethod == null)
            {
                WarnContractOnce("UnregisterObserver", null);
                return false;
            }

            var parameters = _registerMethod.GetParameters();
            if (parameters.Length != 3)
            {
                WarnContractOnce("RegisterObserver(Unit, ObserverPriority, float)", null);
                return false;
            }

            var priorityType = parameters[1].ParameterType;
            if (!priorityType.IsEnum)
            {
                WarnContractOnce("RegisterObserver priority enum", null);
                return false;
            }

            _lowPriority = Enum.Parse(priorityType, "Low");
            _highPriority = Enum.Parse(priorityType, "High");
            return true;
        }

        private void BindInstanceDelegates()
        {
            _observerIdOf = BindInstanceDelegate<ObserverIdOfDelegate>("ObserverIdOf", typeof(Component));
            if (_observerIdOf == null)
            {
                WarnContractOnce("ObserverIdOf", null);
            }

            _tryGetLastKnown = BindInstanceDelegate<TryGetLastKnownDelegate>(
                "TryGetLastKnown", typeof(int), typeof(int), typeof(Vector3).MakeByRefType());
            if (_tryGetLastKnown == null)
            {
                WarnContractOnce("TryGetLastKnown", null);
            }

            _sampleLight01 = BindInstanceDelegate<SampleLight01Delegate>("SampleLight01", typeof(Vector3));
            if (_sampleLight01 == null)
            {
                WarnContractOnce("SampleLight01", null);
            }
        }

        private T BindInstanceDelegate<T>(string name, params Type[] argumentTypes) where T : Delegate
        {
            var method = _serviceType.GetMethod(name, argumentTypes);
            return method != null ? (T)Delegate.CreateDelegate(typeof(T), _service, method) : null;
        }

        private void ForwardStateChanged(int observerId, int targetUnitId, AwarenessState state) =>
            StateChanged?.Invoke(observerId, targetUnitId, state);

        private void WarnContractOnce(string member, Exception exception)
        {
            if (_contractWarned)
            {
                return;
            }

            _contractWarned = true;
            Debug.LogError(
                "[Jobs] PerceptionObserverFeed cannot reflect PerceptionService member '" + member +
                "'; guard awareness and light sampling are off. " +
                (exception != null ? exception.Message : string.Empty));
        }

        private static Type ResolveServiceType()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                var type = assemblies[i].GetType(ServiceTypeName, false);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }
    }
}
