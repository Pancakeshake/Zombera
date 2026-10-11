// Read the assembled run's actual transform positions and world bounds.
//
// Trivial and fast - no imports, no material upgrade - so it stays inside the
// pipeline's 5 second main-thread budget where VerifyInScene does not.

var root = UnityEngine.GameObject.Find("ARTKIT_VERIFY");
if (root == null) return "no ARTKIT_VERIFY root";

var sb = new System.Text.StringBuilder();
sb.Append("root world pos = " + root.transform.position.ToString("F3") + "\n");
sb.Append("root local pos = " + root.transform.localPosition.ToString("F3") + "\n");

foreach (UnityEngine.Transform child in root.transform)
{
    var r = child.GetComponentInChildren<UnityEngine.Renderer>();
    sb.Append(string.Format("{0,-22} world={1} local={2}", child.name,
        child.position.ToString("F3"), child.localPosition.ToString("F3")));
    sb.Append(r != null
        ? "  rendererBounds center=" + r.bounds.center.ToString("F3")
          + " size=" + r.bounds.size.ToString("F3")
        : "  no renderer");
    sb.Append("\n");
}

return sb.ToString();
