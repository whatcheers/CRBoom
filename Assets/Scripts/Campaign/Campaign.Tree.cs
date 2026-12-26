using System.Collections;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    // The Tree of Five Seasons: lose it in any mission and that mission starts again
    public partial class Campaign
    {
        StructureGraph seasonsTree;
        int treePieces;
        float treeAt;
        bool treeSafe;   // CamBot's fight sees to it there itself, after the story nobody counts, and once is enough

        // Down is down as CamBot has it: fewer than half its pieces stand
        void WatchTree()
        {
            if (treeSafe || Time.unscaledTime < treeAt) return;
            treeAt = Time.unscaledTime + .5f;
            if (treePieces == 0)
            {
                var root = GameObject.Find("Tree of Five Seasons");
                if (root && root.TryGetComponent(out seasonsTree)) treePieces = seasonsTree.pieces.Length;   // all it was built of: some may be down already
                if (treePieces == 0) return;
            }
            if (seasonsTree && seasonsTree.Standing * 2 >= treePieces) return;
            treeSafe = true;
            StopAllCoroutines();                                                  // the mission is over, whatever it was saying
            StartCoroutine(TreeLost());
        }

        IEnumerator TreeLost()
        {
            Debug.Log($"CAMPAIGN the tree is down: mission {mission} starts over");
            Cut();
            if (view) view.Black(false);
            StoryTalk.Hush();
            Hush();
            chatter.Clear();
            Marks.Clear();
            Route = null;
            Aim(CampaignText.T("04_tree_down"));
            yield return new WaitForSeconds(4);
            Restart(mission);                                                     // its checkpoint flags stand
        }
    }
}
