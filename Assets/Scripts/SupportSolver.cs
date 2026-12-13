using System;
using System.Collections.Generic;

namespace AlliantTower
{
    /// <summary>
    /// Pure support logic, no scene access. Floods upward from the anchored pieces; a piece is held
    /// once at least minSupport of the pieces it rests on are held. With minSupport 1 everywhere this
    /// is a plain "is there any path to the ground" flood fill.
    /// </summary>
    public class SupportSolver
    {
        readonly int[][] dependents;   // dependents[i] = pieces resting on i
        readonly int[] need, count;
        readonly bool[] anchored, intact, held;
        readonly Queue<int> open = new Queue<int>();

        public int IntactCount { get; private set; }

        public SupportSolver(int[][] restsOn, int[] minSupport, bool[] anchored)
        {
            int n = restsOn.Length;
            this.anchored = anchored;
            need = new int[n]; count = new int[n]; intact = new bool[n]; held = new bool[n];
            var lists = new List<int>[n];
            for (int i = 0; i < n; i++) lists[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                intact[i] = true;
                need[i] = Math.Max(1, minSupport[i]);
                foreach (int below in restsOn[i]) lists[below].Add(i);
            }
            dependents = new int[n][];
            for (int i = 0; i < n; i++) dependents[i] = lists[i].ToArray();
            IntactCount = n;
        }

        /// <summary>Takes a piece out of the structure. False if it was already out.</summary>
        public bool Remove(int i)
        {
            if (!intact[i]) return false;
            intact[i] = false;
            IntactCount--;
            return true;
        }

        /// <summary>Fills result with every intact piece that no longer has enough support.</summary>
        public void FindUnsupported(List<int> result)
        {
            result.Clear();
            int n = intact.Length;
            for (int i = 0; i < n; i++)
            {
                count[i] = 0;
                held[i] = anchored[i] && intact[i];
                if (held[i]) open.Enqueue(i);
            }
            while (open.Count > 0)
                foreach (int above in dependents[open.Dequeue()])
                    if (intact[above] && !held[above] && ++count[above] >= need[above])
                    {
                        held[above] = true;
                        open.Enqueue(above);
                    }
            for (int i = 0; i < n; i++)
                if (intact[i] && !held[i]) result.Add(i);
        }
    }
}
