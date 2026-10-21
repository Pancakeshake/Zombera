using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgentScripts
{
    /// <summary>
    ///     Reports the world-space geometry of both nurses and frames the Scene View on the pair, so the
    ///     retopo asset can be compared against the character it is meant to replace in one look.
    /// </summary>
    /// <remarks>
    ///     The numbers and the picture are both required here. <c>SkinnedMeshRenderer.localBounds</c> came
    ///     back as <c>center=(0,0,0) size=(0.02,0.02,0.01)</c> for the retopo rig and
    ///     <c>size=(0.95,1.70,0.93)</c> for the original - a 100x difference that is NOT a scale error but
    ///     the two armatures being imported at different object scales, so the same rig space means
    ///     different things. <c>Renderer.bounds</c> is world space and so is directly comparable; the
    ///     screenshot then confirms the world-space reading is the one that matches what is on screen.
    /// </remarks>
    public static class FrameNursesInSceneView
    {
        public static string Run()
        {
            var sb = new StringBuilder(2048);
            var scene = SceneManager.GetActiveScene();
            sb.AppendLine($"active scene '{scene.name}'");

            var nurses = new[] { "Nurse_Zombie", "Nurse_Retopo" }
                .Select(n => scene.GetRootGameObjects().FirstOrDefault(r => r.name == n))
                .Where(g => g != null)
                .ToArray();

            if (nurses.Length == 0)
            {
                const string msg = "[FrameNurses] neither Nurse_Zombie nor Nurse_Retopo is a root object";
                Debug.LogError(msg);
                return msg;
            }

            var union = new Bounds();
            var first = true;
            foreach (var go in nurses)
            {
                sb.AppendLine();
                sb.AppendLine($"=== {go.name} ===");
                sb.AppendLine($"  world pos={go.transform.position} rot={go.transform.eulerAngles} " +
                              $"lossyScale={go.transform.lossyScale}");

                var renderers = go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers)
                {
                    var b = r.bounds;
                    sb.AppendLine($"  renderer {r.name} ({r.GetType().Name})");
                    sb.AppendLine($"      world center={b.center}  size={b.size}");
                    sb.AppendLine($"      world y {b.min.y:F4} .. {b.max.y:F4}   height={b.size.y:F4}");
                }

                if (renderers.Length == 0)
                    continue;

                var rb = Union(renderers);
                if (first)
                {
                    union = rb;
                    first = false;
                }
                else
                {
                    union.Encapsulate(rb);
                }

                // Landmarks, in world space, so "upright" is a measurement and not an impression.
                var head = Find(go.transform, "head");
                var foot = Find(go.transform, "foot");
                if (head != null && foot != null)
                    sb.AppendLine($"  world head y={head.position.y:F4}  foot y={foot.position.y:F4}  " +
                                  $"-> {(head.position.y > foot.position.y ? "UPRIGHT" : "UPSIDE DOWN")}");

                var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr != null)
                {
                    // Explicit null check, NOT `?.`. GetComponent returns Unity's fake-null object rather
                    // than a real null, so the null-conditional operator happily dereferences it and the
                    // accessor throws MissingComponentException - measured, on `char1`, which has no
                    // Animator at all.
                    var anim = smr.GetComponent<Animator>();
                    var avatarName = anim != null && anim.avatar != null ? anim.avatar.name : "none";
                    var controller = anim != null && anim.runtimeAnimatorController != null
                        ? anim.runtimeAnimatorController.name
                        : "none";
                    sb.AppendLine($"  bones={smr.bones?.Length} rootBone={smr.rootBone?.name} " +
                                  $"avatar={avatarName} controller={controller}");
                }
            }

            sb.AppendLine();
            sb.AppendLine($"union bounds center={union.center} size={union.size}");

            var view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                sb.AppendLine("[WARN] no active Scene View - nothing framed");
                Debug.Log(sb.ToString());
                return sb.ToString();
            }

            // Look along -Z from in front of the pair, at the height of the union centre, and give the view
            // headroom for the full height plus margin. `size` is the HALF-height of an orthographic view,
            // and roughly the framing distance for a perspective one, so it is derived from the union
            // rather than fixed - a fixed size framed the 1.7 m characters as a speck.
            var pivot = union.center;
            var distance = Mathf.Max(union.size.y, union.size.x) * 1.6f;
            var eye = pivot + new Vector3(0f, 0f, -distance);
            view.pivot = pivot;
            view.rotation = Quaternion.LookRotation(pivot - eye, Vector3.up);
            view.orthographic = false;
            view.size = Mathf.Max(union.size.y, union.size.x) * 0.75f;
            view.Repaint();

            sb.AppendLine($"framed: pivot={pivot} eye={eye} size={view.size:F3} " +
                          $"distance={distance:F3}");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        private static Bounds Union(Renderer[] rs)
        {
            var b = rs[0].bounds;
            for (var i = 1; i < rs.Length; i++)
                b.Encapsulate(rs[i].bounds);
            return b;
        }

        private static Transform Find(Transform root, string fragment)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name.ToLowerInvariant().Contains(fragment));
        }
    }
}
