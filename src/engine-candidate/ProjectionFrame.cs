using System;
using System.Collections.Generic;

namespace TuringSignalRelay
{
    // Declaration order is the persisted field order of the observer wire format.
    [Serializable]
    public sealed class ObserverEntity
    {
        public int id;
        public int side;
        public int kind;
        public int visibleToMask;
        public int zoneWidth;
        public int zoneHeight;
        public float x;
        public float y;
        public string label;
        public string shortLabel;
        public string activity;
        public bool suppressed;
    }

    [Serializable]
    public sealed class ObserverLink
    {
        public int from;
        public int to;
        public bool connected;
    }

    [Serializable]
    public sealed class ObserverFrame
    {
        public int protocolVersion;
        public string type;
        public int tick;
        public int durationTicks = 9000;
        public int width = 96;
        public int height = 96;
        public bool staticTerrainKnown;
        public int[] terrain = new int[0];
        public int[] visibleToMask = new int[0];
        public int[] scoreHalfPoints = new int[2];
        public ObserverEntity[] entities = new ObserverEntity[0];
        public ObserverLink[] links = new ObserverLink[0];
        public string weather = "Clear";
        public string eventText = "";
        public string rulesVersion = "observer-fixture";
        public float hubProgress;
        public float[] hubProgressBySide = new float[2];
        public int eventFocusId = -1;
        public int nextEventTick = -1;
        public string[] teamSummary = new string[2];
        public string[] scoreBreakdown = new string[2];
        public string[] unitRoster = new string[2];
        public string latestScore = "";
        public string matchSummary = "";

        internal void ReuseUnchangedMap(ObserverFrame previous)
        {
            if (previous is null || (width, height) != (previous.width, previous.height))
                return;
            terrain = KeepPreviousIfEqual(terrain, previous.terrain);
            visibleToMask = KeepPreviousIfEqual(visibleToMask, previous.visibleToMask);
        }

        private static int[] KeepPreviousIfEqual(int[] current, int[] previous)
        {
            if (current.Length == previous.Length)
            {
                int remaining = current.Length;
                while (remaining != 0)
                {
                    remaining--;
                    if (current[remaining] != previous[remaining])
                        return current;
                }
                return previous;
            }
            return current;
        }

        public void Validate()
        {
            if (!IsCompleteFrame())
                throw new ArgumentException("Invalid observer frame.");

            RequireLayer(terrain, "Invalid terrain.");
            RequireLayer(visibleToMask, "Invalid visibility mask.");

            var knownIds = new HashSet<int>();
            foreach (ObserverEntity item in entities)
            {
                if (item is null || item.id < 0 || !knownIds.Add(item.id) || !FitsMap(item))
                    throw new ArgumentException("Invalid observer entity.");
            }
            foreach (ObserverLink edge in links)
            {
                if (edge is null || !knownIds.Contains(edge.from) || !knownIds.Contains(edge.to))
                    throw new ArgumentException("Invalid observer link.");
            }
        }

        private bool IsCompleteFrame()
        {
            if (protocolVersion != 1 || type != "observer-frame" || durationTicks <= 0 ||
                !Within(tick, durationTicks) || width < 1 || width > 96 || height < 1 || height > 96)
                return false;

            return scoreHalfPoints?.Length == 2 &&
                terrain?.Length == width * height && visibleToMask?.Length == terrain.Length &&
                entities != null && links != null && hubProgress >= 0f && hubProgress <= 1f;
        }

        private bool FitsMap(ObserverEntity item) =>
            item.side >= -1 && item.side <= 1 && Within(item.kind, 4) &&
            Within(item.zoneWidth, width) && Within(item.zoneHeight, height) &&
            item.x >= 0f && item.x < width && item.y >= 0f && item.y < height &&
            Within(item.visibleToMask, 3);

        private static bool Within(int value, int maximum) => value >= 0 && value <= maximum;

        private static void RequireLayer(int[] entries, string error)
        {
            foreach (int entry in entries)
                if (!Within(entry, 3)) throw new ArgumentException(error);
        }

        public bool Visible(ObserverEntity entity, int side) => side switch
        {
            -1 => true,
            0 => (entity.visibleToMask & 1) != 0,
            1 => (entity.visibleToMask & 2) != 0,
            _ => throw new ArgumentOutOfRangeException(nameof(side))
        };
    }

    [Serializable]
    public sealed class ObserverSnapshotResponse
    {
        public int protocolVersion;
        public int tick;
        public string status;
        public ObserverFrame snapshot;
    }

    [Serializable]
    public sealed class ObserverRecording
    {
        public string type;
        public int replayVersion;
        public int ticksPerSecond;
        public ObserverFrame[] frames;
    }
}
