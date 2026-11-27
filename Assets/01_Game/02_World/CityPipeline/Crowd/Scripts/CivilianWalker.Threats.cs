using UnityEngine;

namespace Zombera.World.Crowd
{
    public sealed partial class CivilianWalker
    {
        private bool _threatFleeing;
        private Vector2 _threatXZ;

        /// <summary>True while the run gait was armed by a crowd threat, not by stealth or dialogue.</summary>
        public bool IsThreatFleeing => _threatFleeing;

        /// <summary>
        ///     Arms or clears the threat-owned run. <paramref name="awayFrom" /> is the fight point; every
        ///     tick the walker reverses its current sidewalk target if that target is closer to the fight.
        /// </summary>
        public void SetThreatFleeing(bool fleeing, Vector3 awayFrom)
        {
            _threatFleeing = fleeing;
            if (!fleeing) return;

            _threatXZ = new Vector2(awayFrom.x, awayFrom.z);
            ReverseAwayFromThreat();
        }

        /// <summary>
        ///     Reverses one path target only when the step toward it moves closer to the threat. Direction,
        ///     not target distance, is the test: a long 240 m segment has a far endpoint on both sides of
        ///     the fight. A corner link that heads toward the threat is dropped so
        ///     <see cref="ResolvePathEnd" /> can pick an away link.
        /// </summary>
        private void ReverseAwayFromThreat()
        {
            if (_graph == null || _graph.PathCount == 0) return;

            var toThreat = _threatXZ - _position;
            if (toThreat.sqrMagnitude < 0.000001f) return;

            if (_hasLinkTarget)
            {
                if (DotTowardThreat(_linkTarget - _position, toThreat) <= 0.0001f) return;
                _hasLinkTarget = false;
                return;
            }

            // A zero-budget end step leaves the target unresolved until movement resumes.
            if (!HasTarget()) return;

            var path = _graph.GetPath(_pathIndex);
            var target = path.PointAt(_targetIndex);
            if (DotTowardThreat(target - _position, toThreat) <= 0.0001f) return;

            var oldDirection = _direction;
            _direction = -_direction;
            _targetIndex = Mathf.Clamp(_targetIndex - oldDirection, 0, path.LastIndex);
            var away = TargetPosition() - _position;
            if (away.sqrMagnitude > 0.000001f) _lastMoveDirection = away.normalized;
        }

        /// <summary>
        ///     Picks the link whose direction is most opposite the threat. Ties keep graph order, so the
        ///     same graph + same threat is deterministic. No RNG is consumed while threat-fleeing.
        /// </summary>
        private SidewalkLink ChooseAwayLink(SidewalkLink[] links)
        {
            var away = _position - _threatXZ;
            var best = links[0];
            var bestScore = LinkAwayScore(best, away);
            for (var i = 1; i < links.Length; i++)
            {
                var score = LinkAwayScore(links[i], away);
                if (score <= bestScore) continue;
                best = links[i];
                bestScore = score;
            }

            return best;
        }

        private float LinkAwayScore(SidewalkLink link, Vector2 away)
        {
            // The link endpoint is the junction itself, so score the next point along the target path:
            // at a fork both endpoints can be the same point while the routes diverge after it.
            var path = _graph.GetPath(link.TargetPath);
            var index = link.TargetIsEnd ? Mathf.Max(0, path.LastIndex - 1) : Mathf.Min(1, path.LastIndex);
            var direction = path.PointAt(index) - _position;
            if (direction.sqrMagnitude < 0.000001f) return -1f;
            if (away.sqrMagnitude < 0.000001f) return -direction.sqrMagnitude;
            return DotTowardThreat(direction, away);
        }

        private static float DotTowardThreat(Vector2 direction, Vector2 toThreat)
        {
            return direction.x * toThreat.x + direction.y * toThreat.y;
        }
    }
}
