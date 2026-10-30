// Jobs tab "Posts & patrols" section. Authoring arrives with guard posts (P4); the buttons are present
// but disabled, with the P4 note spelled out.
using TMPro;
using UnityEngine;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private void BuildPostsPanel()
        {
            _postsRoot = JobsTabUIPrimitives.CreateRect("PostsAndPatrols", _shell);
            PlaceInShell(_postsRoot, _grid.PostsPanel);
            MakePanel(_postsRoot, PanelMid);

            var title = MakeText(_postsRoot, "PostsTitle", "POSTS & PATROLS", 13f, TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft);
            PlaceInShell(title.rectTransform, _grid.PostsTitle);

            _postsListText = MakeText(_postsRoot, "PostsList", "No guard posts or patrols yet.", 11f, TextMuted,
                FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            PlaceInShell(_postsListText.rectTransform, _grid.PostsList);

            var addRoot = CreatePlaced("AddGuardPost", _postsRoot, _grid.AddGuardPost);
            MakePanel(addRoot, new Color(0.20f, 0.20f, 0.19f, 1f));
            AddDisabledLabel(addRoot, "ADD GUARD POST");

            var patrolRoot = CreatePlaced("DrawPatrol", _postsRoot, _grid.DrawPatrol);
            MakePanel(patrolRoot, new Color(0.20f, 0.20f, 0.19f, 1f));
            AddDisabledLabel(patrolRoot, "DRAW PATROL");

            var note = MakeText(_postsRoot, "PostsNote", "arrives with guard posts (P4)", 10f,
                new Color(0.78f, 0.64f, 0.38f, 1f), FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            PlaceInShell(note.rectTransform, _grid.PostsNote);
        }

        private void AddDisabledLabel(RectTransform parent, string label)
        {
            var text = MakeText(parent, "Label", label, 10f, new Color(0.62f, 0.60f, 0.55f, 1f),
                FontStyles.Bold, TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }
    }
}
