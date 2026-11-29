namespace Zombera.World.Traffic
{
    // Scope: last-resort recycling of wedged cars. A dead end is recycled at once; a gridlock ring (every lane
    // of a block full, each front car waiting for room on the next) is broken by recycling one waiting car.
    public sealed partial class TrafficSimulation
    {
        /// <summary>Cars recycled because they waited at a junction past the gridlock bound.</summary>
        public int GridlockRecycles { get; private set; }

        private void RecycleWedgedCars()
        {
            RecycleCarsAtDeadEnds();
            RecycleGridlockedCar();
        }

        // One car per step: the longest waiter in the ring frees its lane, so the ring moves again and the
        // other front cars reset their wait instead of all vanishing together.
        private void RecycleGridlockedCar()
        {
            var bound = _settings.Motion.JunctionGridlockRecycleSeconds;
            if (bound <= 0f) return;

            var worst = -1;
            var worstSeconds = bound;
            for (var i = 0; i < _cars.Count; i++)
            {
                var car = _cars[i];
                if (car.IsDirected || car.State != TrafficMotionState.WaitingAtJunction) continue;
                if (car.StoppedSeconds < worstSeconds) continue;
                worst = i;
                worstSeconds = car.StoppedSeconds;
            }

            if (worst < 0) return;
            RemoveCarAt(worst, TrafficDespawnReason.Gridlock);
            GridlockRecycles++;
        }
    }
}
