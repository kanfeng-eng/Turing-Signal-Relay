using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TuringSignalRelay
{
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ObserverGraph : MaskableGraphic
    {
        private static readonly Color32 Surface = new Color32(10, 28, 38, 255);
        private static readonly Color32 Elapsed = new Color32(83, 174, 175, 14);
        private static readonly Color32 Grid = new Color32(48, 80, 91, 105);
        private static readonly Color32 Cursor = new Color32(174, 214, 213, 170);
        private static readonly Color32 Red = new Color32(255, 142, 121, 255);
        private static readonly Color32 Blue = new Color32(102, 219, 226, 255);

        public IList<ObserverFrame> Frames;
        public int Last;
        public bool Live;

        private readonly List<int> scoreChanges = new List<int>();
        private IList<ObserverFrame> measuredFrames;
        private ObserverFrame firstMeasured, lastMeasured;
        private int measuredCount;
        private float minimum, maximum;

        protected override void OnPopulateMesh(VertexHelper helper)
        {
            helper.Clear();
            Rect area = rectTransform.rect;
            if (area.width < 20 || area.height < 20)
                return;
            DrawRect(helper, area.xMin, area.yMin, area.width, area.height, Surface);
            Rect plot = new Rect(area.xMin + 9, area.yMin + 9, area.width - 18, area.height - 18);
            bool hasScores = Frames != null && Frames.Count > 0;
            int current = hasScores ? Mathf.Clamp(Last, 0, Frames.Count - 1) : 0;
            int duration = 1;
            float cursorX = plot.xMin;
            if (hasScores)
            {
                duration = Mathf.Max(1, Live ? Frames[current].durationTicks : Frames[Frames.Count - 1].tick);
                cursorX = PointX(Frames[current].tick, plot, duration);
                DrawRect(helper, plot.xMin, plot.yMin, cursorX - plot.xMin, plot.height, Elapsed);
            }
            for (int row = 0; row <= 3; row++)
                DrawRect(helper, plot.xMin, plot.yMin + plot.height * row / 3 - .5f, plot.width, 1, Grid);
            for (int column = 0; column <= 4; column++)
                DrawRect(helper, plot.xMin + plot.width * column / 4 - .5f, plot.yMin, 1, plot.height, Grid);
            if (!hasScores)
                return;

            MeasureScores();
            DrawRect(helper, cursorX - .5f, plot.yMin - 4, 1, plot.height + 8, Cursor);
            DrawRect(helper, cursorX - 2, plot.yMin - 5, 4, 2, Cursor);
            int lastChange = scoreChanges.BinarySearch(current);
            if (lastChange < 0) lastChange = ~lastChange - 1;
            int stride = Mathf.Max(1, Mathf.CeilToInt((scoreChanges.Count - 1) / 140f));
            DrawSeries(helper, plot, duration, current, lastChange, stride, 1, Blue);
            DrawSeries(helper, plot, duration, current, lastChange, stride, 0, Red);
        }

        private void MeasureScores()
        {
            // A replay reuses its scale after seeking. Live history only measures appended snapshots.
            if (measuredFrames != Frames || measuredCount > Frames.Count || firstMeasured != Frames[0] ||
                (measuredCount > 0 && lastMeasured != Frames[measuredCount - 1]))
            {
                measuredFrames = Frames;
                firstMeasured = Frames[0];
                measuredCount = 0;
                scoreChanges.Clear();
                minimum = 0;
                maximum = 1;
            }
            for (; measuredCount < Frames.Count; measuredCount++)
            {
                int[] scores = Frames[measuredCount].scoreHalfPoints;
                int[] previous = measuredCount == 0 ? null : Frames[measuredCount - 1].scoreHalfPoints;
                if (previous == null || scores[0] != previous[0] || scores[1] != previous[1])
                    scoreChanges.Add(measuredCount);
                minimum = Mathf.Min(minimum, Mathf.Min(scores[0], scores[1]));
                maximum = Mathf.Max(maximum, Mathf.Max(scores[0], scores[1]));
            }
            lastMeasured = Frames[measuredCount - 1];
        }

        private void DrawSeries(VertexHelper helper, Rect plot, int duration, int last, int lastChange, int stride, int side, Color32 teamColor)
        {
            ObserverFrame first = Frames[0];
            Vector2 previous = new Vector2(PointX(first.tick, plot, duration), PointY(first, side, plot));
            for (int change = 0; change < lastChange;)
            {
                change = Mathf.Min(change + stride, lastChange);
                ObserverFrame frame = Frames[scoreChanges[change]];
                Vector2 point = new Vector2(PointX(frame.tick, plot, duration), PointY(frame, side, plot));
                DrawStep(helper, previous, point, teamColor);
                previous = point;
            }
            ObserverFrame current = Frames[last];
            Vector2 finish = new Vector2(PointX(current.tick, plot, duration), PointY(current, side, plot));
            DrawStep(helper, previous, finish, teamColor);
            DrawDiamond(helper, finish, 3f, teamColor);
        }

        private static void DrawStep(VertexHelper helper, Vector2 previous, Vector2 point, Color32 color)
        {
            DrawRect(helper, previous.x, previous.y - 1, point.x - previous.x, 2, color);
            DrawRect(helper, point.x - .8f, Mathf.Min(previous.y, point.y), 1.6f, Mathf.Abs(point.y - previous.y), color);
        }

        private static float PointX(int tick, Rect plot, int duration)
        {
            return Mathf.Lerp(plot.xMin, plot.xMax, (float)tick / duration);
        }

        private float PointY(ObserverFrame frame, int side, Rect plot)
        {
            float value = Mathf.InverseLerp(minimum, maximum, frame.scoreHalfPoints[side]);
            // Separate the trails when the teams have identical scores.
            float tie = frame.scoreHalfPoints[0] == frame.scoreHalfPoints[1] ? (side == 0 ? 2.2f : -2.2f) : 0;
            return Mathf.Lerp(plot.yMin + 4, plot.yMax - 4, value) + tie;
        }

        private static void DrawRect(VertexHelper helper, float x, float y, float width, float height, Color32 color)
        {
            if (width <= 0 || height <= 0)
                return;
            AddQuad(helper, new Vector2(x, y), new Vector2(x, y + height),
                new Vector2(x + width, y + height), new Vector2(x + width, y), color);
        }

        private static void DrawDiamond(VertexHelper helper, Vector2 center, float radius, Color32 color)
        {
            AddQuad(helper, center + Vector2.left * radius, center + Vector2.up * radius,
                center + Vector2.right * radius, center + Vector2.down * radius, color);
        }

        private static void AddQuad(VertexHelper helper, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int start = helper.currentVertCount;
            helper.AddVert(a, color, Vector2.zero);
            helper.AddVert(b, color, Vector2.zero);
            helper.AddVert(c, color, Vector2.zero);
            helper.AddVert(d, color, Vector2.zero);
            helper.AddTriangle(start, start + 1, start + 2);
            helper.AddTriangle(start, start + 2, start + 3);
        }
    }
}
