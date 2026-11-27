using UnityEngine;

namespace Zombera.World.Traffic
{
    // The player-block half of the traffic tick: the continuous-block timer, the once-per-block honk, the
    // give-up U-turn onto the lane's twin, chain propagation to the queue behind, and the lane marks the
    // successor policy uses so no new car joins a queue that is draining.
    public sealed partial class TrafficSimulation
    {
        /// <summary>Seconds at each end of the timed U-turn over which the reported pose blends.</summary>
        private const float UTurnBlendSeconds = 0.5f;

        /// <summary>
        ///     Advances one car's block episode, whether the thing in the road is the player or a person.
        ///     <paramref name="playerGap" /> and <paramref name="personGap" /> are finite when the car itself
        ///     sees that source ahead; the chain flags say the leader was blocked last tick, so a queue counts
        ///     as blocked without each car seeing the person. The give-up U-turn is planned clear of whatever
        ///     is directly in front: the nearer of the player and the person, or for a queue member the
        ///     blocked leader standing short of it.
        /// </summary>
        private void UpdatePlayerBlock(TrafficSimCar car, float deltaTime, Vector3 playerPosition,
            float playerGap, float personGap, Vector3 personPosition, bool personHold, bool playerChainBlocked,
            bool personChainBlocked, int leaderIndex)
        {
            TickPostTurnPresentationPose(car);
            var directlyPlayer = IsFinitePlayerGap(playerGap);
            var directlyPerson = IsFinitePlayerGap(personGap) || personHold;
            var playerBlocked = directlyPlayer || playerChainBlocked;
            var personBlocked = directlyPerson || personChainBlocked;
            car.DirectlyPlayerBlocked = directlyPlayer;
            car.DirectlyPersonBlocked = directlyPerson;
            car.PlayerBlockedLastTick = playerBlocked;
            car.PersonBlockedLastTick = personBlocked;
            if (!playerBlocked && !personBlocked)
            {
                ResetPlayerBlockEpisode(car);
                return;
            }

            car.PlayerBlockedSeconds += deltaTime;
            var motion = _settings.Motion;

            if (!car.HonkedThisBlock && car.PlayerBlockedSeconds >= motion.HonkAfterSeconds)
            {
                car.HonkedThisBlock = true;
                car.HonkCount++;
                HonkTotal++;
                _honked.Add(new TrafficHonkEvent(car.Id, car.Position, car.PlayerBlockedSeconds,
                    !directlyPlayer && !directlyPerson));
            }

            // A directed (police/armed) car is exempt from the give-up U-turn: it stops and waits for the
            // player instead of turning around and abandoning its route.
            if (car.IsDirected) return;

            if (car.PlayerBlockedSeconds < motion.PlayerBlockGiveUpSeconds) return;
            if (ElapsedSeconds < car.NextUTurnAttemptSeconds) return;

            // With both a player and a person directly ahead, the nearer one names the manoeuvre's clearance:
            // on a tie the player wins, matching the state naming in TrafficCarMotion.Step.
            var personNearer = directlyPerson && (!directlyPlayer || personGap < playerGap);
            car.NextUTurnAttemptSeconds = ElapsedSeconds + Mathf.Max(0.05f, motion.UTurnMergeRetrySeconds);
            TryStartPlayerUTurn(car, ResolveGiveUpClearance(car, playerPosition, personPosition,
                personNearer, directlyPlayer, leaderIndex));
        }

        /// <summary>
        ///     Point the give-up manoeuvre must stay clear of. The nearer directly seen obstacle wins: a
        ///     person nearer than the player, or the player nearer than the person; a queue member with no
        ///     direct obstacle uses its blocked leader, which is physically short of whatever stops the
        ///     leader.
        /// </summary>
        private Vector3 ResolveGiveUpClearance(TrafficSimCar car, Vector3 playerPosition,
            Vector3 personPosition, bool personNearer, bool playerDirect, int leaderIndex)
        {
            if (personNearer) return personPosition;
            if (playerDirect) return playerPosition;
            if (car.PersonBlockedLastTick && leaderIndex >= 0 && leaderIndex < _cars.Count)
                return _cars[leaderIndex].Position;
            return playerPosition;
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
            car.UTurnStartPosition = car.Position;
            car.UTurnStartTangent = car.Tangent;
            car.UTurnRefusal = TrafficUTurnRefusal.None;
            car.UTurnMergeBlockingCarId = -1;
            car.UTurnMergeBlockingDistance = 0f;
            car.State = TrafficMotionState.TurningAround;
            car.Kinematics.Speed = Mathf.Max(0.1f, plan.ExitSpeedMetersPerSecond);
            // The timed path leaves the graph until it rejoins the twin, so no previous lane can be
            // sampled behind it: clear the trail rather than carry the blocked lane's chain into the turn.
            car.Kinematics.ResetTrail();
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

            // Keep the chain flags alive for the queue behind while the car is still physically turning.
            car.PlayerBlockedLastTick = true;
            car.PersonBlockedLastTick = true;
            if (car.UTurnElapsed < plan.DurationSeconds)
            {
                if (TrafficUTurn.TrySample(plan, car.UTurnElapsed, out var position, out var tangent))
                {
                    BlendUTurnPose(car, plan, car.UTurnElapsed, ref position, ref tangent);
                    tangent = TrafficPoseYawLimit.Limit(ref car.Kinematics, tangent,
                        _settings.Motion.MaxPoseYawRateDegreesPerSecond, deltaTime);
                    car.Position = position;
                    car.Tangent = tangent;
                }

                return;
            }

            FinishUTurn(car, plan, deltaTime);
        }

        /// <summary>
        ///     The timed path writes its own pose while every other car reports a rounded one. Blending the
        ///     first and last 0.5 s against the poses the car actually reports either side removes the pop at
        ///     the start (rounded lane pose to manoeuvre) and at the finish (manoeuvre to rounded twin pose).
        ///     With rounding off this is a no-op, so the pre-patch behaviour is preserved.
        /// </summary>
        private void BlendUTurnPose(TrafficSimCar car, in TrafficUTurnPlan plan, float elapsed,
            ref Vector3 position, ref Vector3 tangent)
        {
            var motion = _settings.Motion;
            if (motion.CornerRoundingHalfWindowMeters <= 0f) return;

            var blend = Mathf.Min(UTurnBlendSeconds, Mathf.Max(0.01f, plan.DurationSeconds * 0.25f));
            if (elapsed < blend)
            {
                var alpha = Smooth01(elapsed / blend);
                position = Vector3.Lerp(car.UTurnStartPosition, position, alpha);
                tangent = BlendDirection(car.UTurnStartTangent, tangent, alpha);
                return;
            }

            var remaining = plan.DurationSeconds - elapsed;
            if (remaining >= blend) return;

            var endKinematics = TrafficCarKinematics.OnLane(plan.TwinLaneId, plan.TwinDistanceAlong, 0f);
            if (!TrySampleFinalPose(endKinematics, plan, out var endPosition, out var endTangent)) return;

            var endAlpha = Smooth01(1f - Mathf.Max(0f, remaining) / blend);
            position = Vector3.Lerp(position, endPosition, endAlpha);
            tangent = BlendDirection(tangent, endTangent, endAlpha);
        }

        private void FinishUTurn(TrafficSimCar car, in TrafficUTurnPlan plan, float deltaTime)
        {
            var twinLane = _graph.Lanes[plan.TwinLaneId];
            var hadReportedTangent = car.Kinematics.HasLastReportedTangent;
            var lastReportedTangent = car.Kinematics.LastReportedTangent;
            var kinematics = TrafficCarKinematics.OnLane(plan.TwinLaneId, plan.TwinDistanceAlong,
                Mathf.Max(0.1f, plan.ExitSpeedMetersPerSecond));
            if (!TrySampleFinalPose(kinematics, plan, out var position, out var tangent))
            {
                position = plan.EndPosition;
                tangent = twinLane.SampleTangent(plan.TwinDistanceAlong);
            }

            // The timed path is continuous with the lane the car rejoins, so carry the last reported
            // tangent through the lane reset and let the ceiling sweep the last few degrees instead of
            // letting OnLane's cleared state release the whole residual in one tick.
            kinematics.LastReportedTangent = hadReportedTangent ? lastReportedTangent : tangent;
            kinematics.HasLastReportedTangent = hadReportedTangent;
            tangent = TrafficPoseYawLimit.Limit(ref kinematics, tangent,
                _settings.Motion.MaxPoseYawRateDegreesPerSecond, deltaTime);

            car.Position = position;
            car.Tangent = tangent;
            ArmPostTurnPresentationPose(car);
            car.Kinematics = kinematics;
            car.IsTurningAround = false;
            car.UTurnElapsed = 0f;
            car.State = TrafficMotionState.Running;
            ResetPlayerBlockEpisode(car);
            car.PlayerBlockedLastTick = false;
        }

        private bool TrySampleFinalPose(in TrafficCarKinematics kinematics, in TrafficUTurnPlan plan,
            out Vector3 position, out Vector3 tangent)
        {
            var window = _settings.Motion.CornerRoundingHalfWindowMeters;
            if (window > 0f && TrafficRoundedPose.TrySample(_graph, kinematics, window, out position,
                    out tangent)) return true;

            position = plan.EndPosition;
            tangent = _graph.Lanes[plan.TwinLaneId].SampleTangent(plan.TwinDistanceAlong);
            return false;
        }

        private static float Smooth01(float value)
        {
            var t = Mathf.Clamp01(value);
            return t * t * (3f - 2f * t);
        }

        private static Vector3 BlendDirection(Vector3 from, Vector3 to, float alpha)
        {
            if (alpha <= 0f) return from;
            if (alpha >= 1f) return to;
            var blended = from * (1f - alpha) + to * alpha;
            return blended.sqrMagnitude > 0.000001f ? blended.normalized : to;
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
                if (other.Id != ignoredCarId && other.Kinematics.LaneId == twinLaneId)
                {
                    var physical = Mathf.Abs(other.Kinematics.DistanceAlong - twinDistanceAlong);
                    if (physical < requiredGap && physical < nearest)
                    {
                        nearest = physical;
                        blockingCarId = other.Id;
                        blockingDistance = physical;
                    }
                }

                // A live plan is a claim even while the car's physical lane is the one it is leaving.
                if (!other.IsTurningAround || other.UTurnPlan.TwinLaneId != twinLaneId) continue;
                var planned = Mathf.Abs(other.UTurnPlan.TwinDistanceAlong - twinDistanceAlong);
                if (planned >= requiredGap || planned >= nearest) continue;
                nearest = planned;
                blockingCarId = other.Id;
                blockingDistance = planned;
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
            car.DirectlyPersonBlocked = false;
            car.PlayerBlockedLastTick = false;
            car.PersonBlockedLastTick = false;
            car.PersonHoldSeconds = 0f;
            car.UTurnRefusal = TrafficUTurnRefusal.None;
        }

        private static bool IsFinitePlayerGap(float playerGap)
        {
            return !float.IsNaN(playerGap) && !float.IsPositiveInfinity(playerGap)
                   && playerGap < float.MaxValue * 0.5f;
        }
    }
}
