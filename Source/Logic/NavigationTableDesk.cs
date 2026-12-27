using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The Navigation Table surface shared by the volumes: stacks overlapping books on top of
    /// each other, finds a free place for a spread being opened and drags lying books with RMB.
    /// </summary>
    internal sealed class NavigationTableDesk
    {
        private readonly List<DeskBookRig> books = new List<DeskBookRig>();
        private float[][] footprints = new float[0][];
        private float[] thickness = new float[0];
        private int[] order = new int[0];
        private bool[] support = new bool[0];
        private float[] lifts = new float[0];
        private readonly float[] candidate = new float[8];
        private DeskBookRig dragged;
        private SlideRuleRig slideRule;
        private Vector3 dragGrabOffset;
        private float dragPlaneY;

        internal bool IsDragging
        {
            get { return dragged != null; }
        }

        internal void BindSlideRule(SlideRuleRig rig)
        {
            slideRule = rig;
        }

        internal void Add(DeskBookRig book)
        {
            if (book != null && !books.Contains(book))
                books.Add(book);
        }

        internal void Clear()
        {
            EndDrag();
            slideRule = null;
            books.Clear();
        }

        /// <summary>Recomputes how high each volume rests: on the desk, or on the books it overlaps below.</summary>
        internal void Step()
        {
            int n = books.Count;
            if (n == 0)
                return;
            bool ruleOnDesk = slideRule.IsNotNull() && slideRule.OccupiesDeskRestSpot;
            if (ruleOnDesk)
            {
                float ext = slideRule.ExtendedLengthM;
                for (int i = 0; i < n; i++)
                    books[i].EnforceTableBounds(true, ext);
            }
            EnsureBuffers();
            for (int i = 0; i < n; i++)
            {
                books[i].GetDeskFootprint(footprints[i], out thickness[i], out support[i]);
                order[i] = books[i].StackOrder;
            }
            NavigationTableBookMath.ComputeStackLifts(footprints, thickness, order, support, lifts);
            for (int i = 0; i < n; i++)
                books[i].SetStackLift(lifts[i]);
        }

        /// <summary>
        /// Before a closed volume opens: unless the reader placed its spread already, take the first
        /// default place no other book covers (three spreads fit side by side); when every place
        /// is covered the last one is used and the spread lands on top.
        /// </summary>
        internal void PrepareOpenSpot(DeskBookRig book)
        {
            if (book.OrNull()?.IsRestingClosed != true || book.OpenPlacementPinned)
                return;
            Vector3[] spots = book.OpenSpots;
            if (spots.Length == 0)
                return;
            for (int s = 0; s < spots.Length; s++)
            {
                book.GetOpenFootprintAt(spots[s], candidate);
                if (!OverlapsOthers(book))
                {
                    book.SetOpenPlacement(spots[s]);
                    return;
                }
            }
            book.SetOpenPlacement(spots[spots.Length - 1]);
        }

        private bool OverlapsOthers(DeskBookRig book)
        {
            EnsureBuffers();
            float t;
            bool s;
            for (int i = 0; i < books.Count; i++)
            {
                if (ReferenceEquals(books[i], book))
                    continue;
                books[i].GetDeskFootprint(footprints[i], out t, out s);
                if (NavigationTableBookMath.FootprintsOverlap(candidate, footprints[i]))
                    return true;
            }
            return false;
        }

        /// <summary>Starts carrying <paramref name="book"/>; the grab point stays under the pointer.</summary>
        internal bool TryBeginDrag(DeskBookRig book, Ray ray)
        {
            if (book.OrNull()?.CanDragOnDesk != true)
                return false;
            Vector3 pivot = book.DeskPivotLocal;
            Vector3 hit;
            if (!TryHitPlane(book.transform.parent, ray, pivot.y, out hit))
                return false;
            dragged = book;
            dragPlaneY = pivot.y;
            dragGrabOffset = new Vector3(pivot.x - hit.x, 0f, pivot.z - hit.z);
            book.SetDragged(true);
            return true;
        }

        internal void UpdateDrag(Ray ray)
        {
            if (dragged == null)
                return;
            if (!dragged.CanDragOnDesk)
            {
                EndDrag();
                return;
            }
            Vector3 hit;
            if (TryHitPlane(dragged.transform.parent, ray, dragPlaneY, out hit))
            {
                bool ruleOnDesk = slideRule.IsNotNull() && slideRule.OccupiesDeskRestSpot;
                float ext = ruleOnDesk ? slideRule.ExtendedLengthM : 0f;
                dragged.MoveDeskPivot(hit + dragGrabOffset, ruleOnDesk, ext);
            }
        }

        internal void EndDrag()
        {
            dragged.OrNull()?.SetDragged(false);
            dragged = null;
        }

        /// <summary>Intersects the ray with the horizontal plane y = <paramref name="planeY"/> of the table parent.</summary>
        private static bool TryHitPlane(Transform parent, Ray ray, float planeY, out Vector3 hit)
        {
            hit = Vector3.zero;
            if (parent == null)
                return false;
            Vector3 o = parent.InverseTransformPoint(ray.origin);
            Vector3 d = parent.InverseTransformVector(ray.direction);
            if (Mathf.Abs(d.y) < 1e-5f)
                return false;
            float t = (planeY - o.y) / d.y;
            if (t <= 0f)
                return false;
            hit = o + d * t;
            return true;
        }

        private void EnsureBuffers()
        {
            int n = books.Count;
            if (footprints.Length == n)
                return;
            footprints = new float[n][];
            for (int i = 0; i < n; i++)
                footprints[i] = new float[8];
            thickness = new float[n];
            order = new int[n];
            support = new bool[n];
            lifts = new float[n];
        }
    }
}
