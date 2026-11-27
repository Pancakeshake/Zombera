using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Vehicles;

namespace Zombera.World
{
    internal sealed class RegionalTransitPassenger
    {
        public Unit Actor { get; }
        public Vector3 Shore { get; }
        public Vector3 Boarding { get; }
        public int AgentType { get; }
        public int Areas { get; }
        private readonly NavMeshAgent _agent;
        private readonly UnitController _controller;
        private readonly Transform _parent;
        private Rigidbody _physics;
        private readonly bool _restoreController;
        private readonly bool _restoreAgent;

        public RegionalTransitPassenger(Unit actor, NavMeshAgent agent, Vector3 shore, Vector3 boarding)
        {
            Actor = actor;
            Shore = shore;
            Boarding = boarding;
            _agent = agent;
            _controller = actor.Controller;
            _parent = actor.transform.parent;
            AgentType = agent.agentTypeID;
            Areas = agent.areaMask;
            _restoreController = _controller != null && _controller.enabled;
            _restoreAgent = agent.enabled;
        }

        public void Board(Transform vehicle, Vector3 place)
        {
            if (_controller != null)
            {
                _controller.Stop();
                _controller.enabled = false;
            }
            _agent.enabled = false;
            if (Actor.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
            {
                _physics = body;
                body.isKinematic = true;
            }
            Actor.transform.SetParent(vehicle, true);
            Actor.transform.SetLocalPositionAndRotation(place, Quaternion.identity);
            VehicleOccupancy.Seat(Actor, vehicle.gameObject);
            if (DirectControlRegistry.Current == Actor)
                DirectControlRegistry.Suspend(this);
        }

        public void Release(Vector3 point)
        {
            DirectControlRegistry.Resume(this);
            if (Actor == null)
                return;
            var body = Actor.transform;
            body.SetParent(_parent, true);
            body.position = point;
            VehicleOccupancy.Unseat(Actor);
            if (_physics != null)
                _physics.isKinematic = false;
            if (!Actor.IsAlive)
                return;
            if (_agent != null && _restoreAgent)
                _agent.enabled = true;
            if (_controller != null && _restoreController)
                _controller.enabled = true;
        }
    }
}
