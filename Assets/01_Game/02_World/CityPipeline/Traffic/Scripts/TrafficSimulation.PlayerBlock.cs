using UnityEngine;

namespace Zombera.World.Traffic
{
    // The player-block half of the traffic tick: the continuous-block timer, the once-per-block honk, the
    // give-up U-turn onto the lane's twin, chain propagation to the queue behind, and the lane marks the
    // successor policy uses so no new car joins a queue that is draining.
    public sealed partial class TrafficSimulation
    {
        /// <summary>
        ///     Advances one car's player-block episode. <paramref name="playerGap" /> is finite when the car
        ///     itself sees the player ahead; <paramref name="chainBlocked" /> is true when its leader was
        ///     player-blocked last tick, so a queue counts as blocked without each car seeing the player.
        /// </summary>
        private void UpdatePlayerBlock(TrafficSimCar car, float deltaTime, bool hasPlayer,
            Vector3 playerPosition, float playerGap, bool chainBlocked)
        {
            var directlyBlocked = hasPlayer && IsFinitePlayerGap(playerGap);
            car.DirectlyPlayerBlocked = directlyBlocked;
            if (!directlyBlocked && !chainBlocked)
            {
                ResetPlayerBlockEpisode(car);
                car.PlayerBlockedLastTick = false;
                return;
            }

            car.PlayerBlockedLastTick = true;
            car.PlayerBlockedSeconds += deltaTime;
            var motion = _settings.Motion;

            if (!car.HonkedThisBlock && car.PlayerBlockedSeconds >= motion.HonkAfterSeconds)
            {
                car.HonkedThisBlock = true;
                car.HonkCount++;
                HonkTotal++;
                _honked.Add(new TrafficHonkEvent(car.Id, car.Position, car.PlayerBlockedSeconds,
                    !directlyBlocked));
            }

            // A directed (police/armed) car is exempt from the give-up U-turn: it stops and waits for the
            // player instead of turning around and abandoning its route.
            if (car.IsDirected) return;

            if (car.PlayerBlockedSeconds < motion.PlayerBlockGiveUpSeconds) return;
            if (ElapsedSeconds < car.NextUTurnAttemptSeconds) return;

            car.NextUTurnAttemptSeconds = ElapsedSeconds + Mathf.Max(0.05f, motion.UTurnMergeRetrySeconds);
            TryStartPlayerUTurn(car, playerPosition);
        }

        /// <summary>
        ///     Plans the give-up U-turn. A lane with no twin keeps waiting and is counted once per block.
        ///     A lane with a twin searches the free merge gaps within ±<c>UTurnMergeSearchMeters</c> of
        ///     the projected landing and accepts the nearest; when that window is packed, the lower-id
        ///     half of a mutual merge hold may go first. Every remaining refusal is twin-held, which is
        ///     retried next second and is NOT exempt from the give-up bound.
        /// </summary>
        private void TryStartPlayerUTurn(TrafficSimCar car, Vector3 playerPosition)
        {
            if (!TrafficUTurn.TryPlan(_graph, car.Kinematics.LaneId, car.Kinematics.DistanceAlong,
                    car.Position, car.Tangent, playerPosition, _settings.Motion, out var basePlan,
                    out var refusal))
            {
                car.UTurnRefusal = refusal;
                if (refusal == TrafficUTurnRefusal.NoTwin) MarkNoUsableTwin(car);
                else if (refusal != TrafficUTurnRefusal.OffLane) MarkTwinHeld(car);
                return;
            }

            if (!TryFindTwinLanding(car, playerPosition, basePlan, -1, out var plan, out var blockingId,
                    out var blockingDistance)
                && !TryTakePriorityMerge(car, playerPosition, blockingId, out plan))
            {
                car.UTurnRefusal = TrafficUTurnRefusal.MergeOccupied;
                car.UTurnMergeBlockingCarId = blockingId;
                car.UTurnMergeBlockingDistance = blockingDistance;
                MarkTwinHeld(car);
                return;
            }

            BeginPlayerUTurn(car, plan);
        }

        private void BeginPlayerUTurn(TrafficSimCar car, in TrafficUTurnPlan plan)
        {
            car.IsTurningAround = true;
            car.UTurnElapsed = 0f;
            car.UTurnPlan = plan;
            car.UTurnRefusal = TrafficUTurnRefusal.None;
            car.UTurnMergeBlockingCarId = -1;
            car.UTurnMergeBlockingDistance = 0f;
            car.State = TrafficMotionState.TurningAround;
            car.Kinematics.Speed = Mathf.Max(0.1f, plan.ExitSpeedMetersPerSecond);
            car.StoppedSeconds = 0f;
            car.BlockedNoTwin = false;
            car.BlockedTwinHeld = false;
            UTurnTotal++;
        }

        /// <summary>
        ///     Looks for a free landing position on the twin lane. Candidates are tried nearest-first on
        ///     both sides of the projected position; <paramref name="ignoredCarId" /> excludes the mutual
        ///     blocker when the lower-id car has been given priority.
        /// </summary>
        private bool TryFindTwinLanding(TrafficSimCar car, Vector3 playerPosition,
            in TrafficUTurnPlan basePlan, int ignoredCarId, out TrafficUTurnPlan plan, out int blockingId,
            out float blockingDistance)
        {
            plan = basePlan;
            blockingId = -1;
            blockingDistance = 0f;
            var search = Mathf.Max(0f, _settings.Motion.UTurnMergeSearchMeters);
            var step = Mathf.Max(1f, search / 15f);
            var steps = Mathf.Max(0, Mathf.RoundToInt(search / step));
            var minimumOffset = ignoredCarId >= 0
                ? Mathf.Max(0f, _settings.Motion.MinimumGapMeters - 0.01f)
                : 0f;

            for (var i = 0; i <= steps; i++)
            {
                var magnitude = i * step;
                if (magnitude + 0.0001f < minimumOffset) continue;
                if (TryAcceptTwinLanding(car, playerPosition, basePlan.TwinLaneId,
                        basePlan.TwinDistanceAlong + magnitude, ignoredCarId, out plan, out blockingId,
                        out blockingDistance))
                    return true;
                if (magnitude <= 0f) continue;
                if (TryAcceptTwinLanding(car, playerPosition, basePlan.TwinLaneId,
                        basePlan.TwinDistanceAlong - magnitude, ignoredCarId, out plan, out blockingId,
                        out blockingDistance))
                    return true;
            }

            NearestTwinGapBlocker(basePlan.TwinLaneId, basePlan.TwinDistanceAlong, out blockingId,
                out blockingDistance);
            plan = basePlan;
            return false;
        }

        private bool TryAcceptTwinLanding(TrafficSimCar car, Vector3 playerPosition, int twinLaneId,
            float twinDistanceAlong, int ignoredCarId, out TrafficUTurnPlan plan, out int blockingId,
            out float blockingDistance)
        {
            plan = default;
            blockingId = -1;
            blockingDistance = 0f;
            if (!TrafficUTurn.TryPlanAtTwinDistance(_graph, car.Kinematics.LaneId,
                    car.Kinematics.DistanceAlong, car.Position, car.Tangent, playerPosition,
                    _settings.Motion, twinDistanceAlong, out plan, out _))
                return false;

            return IsTwinMergeGapFree(twinLaneId, twinDistanceAlong, ignoredCarId, out blockingId,
                out blockingDistance);
        }

        /// <summary>
        ///     The lower-id car of a mutual merge hold may treat the other car as already yielding and
        ///     take a free gap at least one minimum spacing away from it. Without this, two blocked cars
        ///     on opposite lanes can each hold the other's merge point forever.
        /// </summary>
        private bool TryTakePriorityMerge(TrafficSimCar car, Vector3 playerPosition, int blockerId,
            out TrafficUTurnPlan plan)
        {
            plan = default;
            if (car.Id >= blockerId || !IsMutualMergeHold(car, blockerId)) return false;
            if (!TrafficUTurn.TryPlan(_graph, car.Kinematics.LaneId, car.Kinematics.DistanceAlong,
                    car.Position, car.Tangent, playerPosition, _settings.Motion, out var basePlan,
                    out _))
                return false;

            return TryFindTwinLanding(car, playerPosition, basePlan, blockerId, out plan, out _,
                out _);
        }

        private bool IsMutualMergeHold(TrafficSimCar car, int blockerId)
        {
            var blocker = FindCarById(blockerId);
            if (blocker == null || blocker.IsTurningAround) return false;
            if (blocker.PlayerBlockedSeconds < _settings.Motion.PlayerBlockGiveUpSeconds) return false;

            var blockerLanding = _graph.GetTwinDistanceAlong(blocker.Kinematics.LaneId,
                Mathf.Max(0f, blocker.Kinematics.DistanceAlong - _settings.Motion.UTurnBackUpMeters));
            if (blockerLanding < 0f) return false;

            var requiredGap = Mathf.Max(0.1f, _settings.Motion.MinimumGapMeters - 0.01f);
            return Mathf.Abs(blockerLanding - car.Kinematics.DistanceAlong) < requiredGap;
        }

        private TrafficSimCar FindCarById(int carId)
        {
            for (var i = 0; i < _cars.Count; i++)
            {
                if (_cars[i].Id == carId) return _cars[i];
            }

            return null;
        }

        /// <summary>Drives the timed manoeuvre; on completion the car is exactly on its twin lane.</summary>
        private void AdvanceUTurn(TrafficSimCar car, float deltaTime)
        {
            car.UTurnElapsed += deltaTime;
            var plan = car.UTurnPlan;
            car.StoppedSeconds = 0f;
            car.Kinematics.Speed = Mathf.Max(0.1f, plan.ExitSpeedMetersPerSecond);

            // Keep the chain flag alive for the queue behind while the car is still physically turning.
            car.PlayerBlockedLastTick = true;
            if (car.UTurnElapsed < plan.DurationSeconds)
            {
                if (TrafficUTurn.TrySample(plan, car.UTurnElapsed, out var position, out var tangent))
                {
                    car.Position = position;
                    car.Tangent = tangent;
                }

                return;
            }

            var twinLane = _graph.Lanes[plan.TwinLaneId];
            car.Position = plan.EndPosition;
            car.Tangent = twinLane.SampleTangent(plan.TwinDistanceAlong);
            car.Kinematics = TrafficCarKinematics.OnLane(plan.TwinLaneId, plan.TwinDistanceAlong,
                Mathf.Max(0.1f, plan.ExitSpeedMetersPerSecond));
            car.IsTurningAround = false;
            car.UTurnElapsed = 0f;
            car.State = TrafficMotionState.Running;
            ResetPlayerBlockEpisode(car);
            car.PlayerBlockedLastTick = false;
        }

        private void MarkNoUsableTwin(TrafficSimCar car)
        {
            if (car.BlockedNoTwin) return;
            car.BlockedNoTwin = true;
            BlockedNoTwinTotal++;
        }

        private void MarkTwinHeld(TrafficSimCar car)
        {
            if (car.BlockedTwinHeld) return;
            car.BlockedTwinHeld = true;
            BlockedTwinHeldTotal++;
        }

        /// <summary>
        ///     Nearest car within the minimum spacing of a landing position on the twin lane, ignoring
        ///     <paramref name="ignoredCarId" /> when the lower-id car of a mutual hold has priority.
        /// </summary>
        private bool IsTwinMergeGapFree(int twinLaneId, float twinDistanceAlong, int ignoredCarId,
            out int blockingCarId, out float blockingDistance)
        {
            blockingCarId = -1;
            blockingDistance = 0f;
            var requiredGap = Mathf.Max(0.1f, _settings.Motion.MinimumGapMeters - 0.01f);
            var nearest = float.MaxValue;
            for (var i = 0; i < _cars.Count; i++)
            {
                var other = _cars[i];
                if (other.Id == ignoredCarId) continue;
                if (other.Kinematics.LaneId != twinLaneId) continue;
                var distance = Mathf.Abs(other.Kinematics.DistanceAlong - twinDistanceAlong);
                if (distance >= requiredGap || distance >= nearest) continue;
                nearest = distance;
                blockingCarId = other.Id;
                blockingDistance = distance;
            }

            return blockingCarId < 0;
        }

        private void NearestTwinGapBlocker(int twinLaneId, float twinDistanceAlong, out int blockingCarId,
            out float blockingDistance)
        {
            blockingCarId = -1;
            blockingDistance = 0f;
            var nearest = float.MaxValue;
            for (var i = 0; i < _cars.Count; i++)
            {
                var other = _cars[i];
                if (other.Kinematics.LaneId != twinLaneId) continue;
                var distance = Mathf.Abs(other.Kinematics.DistanceAlong - twinDistanceAlong);
                if (distance >= nearest) continue;
                nearest = distance;
                blockingCarId = other.Id;
                blockingDistance = distance;
            }
        }

        /// <summary>
        ///     A car on the twin lane treats an in-progress U-turn's landing point as an 8 m-ahead leader, so
        ///     it cannot drive through the merge point while the turning car is still in the air. The phantom
        ///     disappears exactly where the real car appears, so spacing stays continuous.
        /// </summary>
        private float NearestUTurnMergeGapAhead(in TrafficCarKinematics follower)
        {
            var nearest = float.PositiveInfinity;
            var connectorLimit = Mathf.Max(_settings.Motion.MaximumConnectorGapMeters,
                follower.NextJoinRadiusMeters);
            for (var i = 0; i < _cars.Count; i++)
            {
                var other = _cars[i];
                if (!other.IsTurningAround) continue;
                if (other.UTurnPlan.TwinLaneId != follower.LaneId) continue;

                var phantom = TrafficCarKinematics.OnLane(follower.LaneId, other.UTurnPlan.TwinDistanceAlong, 0f);
                var gap = TrafficSpacing.GapAhead(_graph, follower, phantom, connectorLimit);
                if (gap < nearest) nearest = gap;
            }

            return nearest;
        }

        /// <summary>True when the nearest car ahead was player-blocked at the end of the previous tick.</summary>
        private bool NearestLeaderIsPlayerBlocked(int index, int count)
        {
            var follower = _cars[index].Kinematics;
            var connectorLimit = Mathf.Max(_settings.Motion.MaximumConnectorGapMeters,
                follower.NextJoinRadiusMeters);
            var nearest = float.PositiveInfinity;
            var leaderIndex = -1;
            for (var j = 0; j < count; j++)
            {
                if (j == index) continue;
                var gap = TrafficSpacing.GapAhead(_graph, follower, _neighbourKinematics[j], connectorLimit);
                if (gap >= nearest) continue;
                nearest = gap;
                leaderIndex = j;
            }

            return leaderIndex >= 0 && _cars[leaderIndex].PlayerBlockedLastTick;
        }

        private void ClearPlayerBlockedLanes()
        {
            for (var i = 0; i < _playerBlockedLanes.Count; i++)
            {
                var laneId = _playerBlockedLanes[i];
                if (laneId >= 0 && laneId < _lanePlayerBlocked.Length) _lanePlayerBlocked[laneId] = false;
            }

            _playerBlockedLanes.Clear();
        }

        private void MarkPlayerBlockedLane(int laneId)
        {
            if (laneId < 0 || laneId >= _lanePlayerBlocked.Length) return;
            if (_lanePlayerBlocked[laneId]) return;
            _lanePlayerBlocked[laneId] = true;
            _playerBlockedLanes.Add(laneId);
        }

        /// <summary>True while the lane is holding the player, so a spawn there would only grow the queue.</summary>
        private bool IsPlayerBlockedLane(int laneId)
        {
            return laneId >= 0 && laneId < _lanePlayerBlocked.Length && _lanePlayerBlocked[laneId];
        }

        private static void ResetPlayerBlockEpisode(TrafficSimCar car)
        {
            car.PlayerBlockedSeconds = 0f;
            car.HonkedThisBlock = false;
            car.BlockedNoTwin = false;
            car.BlockedTwinHeld = false;
            car.NextUTurnAttemptSeconds = 0f;
            car.DirectlyPlayerBlocked = false;
            car.UTurnRefusal = TrafficUTurnRefusal.None;
        }

        private static bool IsFinitePlayerGap(float playerGap)
        {
            return !float.IsNaN(playerGap) && !float.IsPositiveInfinity(playerGap)
                   && playerGap < float.MaxValue * 0.5f;
        }
    }
}
