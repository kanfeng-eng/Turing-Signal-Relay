using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TuringSignalRelay
{
    public sealed class ObserverPlayback
    {
        [Serializable]
        private sealed class RecordingHeader
        {
            public string type;
        }

        [Serializable] private sealed class OwnRecording
        {
            public int ownSide;
            public string[] terrain;
            public OwnFrame[] frames;
        }

        [Serializable] private sealed class OwnFrame
        {
            public int tick;
            public int[] scores;
            public ObserverEntity[] models;
        }

        private void LoadOwn(string text)
        {
            var data = JsonUtility.FromJson<OwnRecording>(text);
            if (data == null || data.ownSide < 0 || data.ownSide > 1 || data.terrain == null || data.terrain.Length != 96 ||
                data.frames == null || data.frames.Length == 0 || data.frames.Length > 902)
                throw new InvalidDataException("Invalid private observer recording.");
            var terrain = new int[96 * 96];
            var visibility = new int[terrain.Length];
            for (int y = 0; y < 96; y++)
            {
                if (data.terrain[y] == null || data.terrain[y].Length != 96) throw new InvalidDataException("Invalid map row.");
                for (int x = 0; x < 96; x++)
                {
                    terrain[y * 96 + x] = data.terrain[y][x] - '0';
                    visibility[y * 96 + x] = 1 << data.ownSide;
                }
            }
            var frames = new List<ObserverFrame>();
            int total = data.frames[data.frames.Length - 1]?.tick ?? -1;
            if (total < 0 || total > 9000) throw new InvalidDataException("Invalid duration.");
            int previous = -1;
            foreach (var sample in data.frames)
            {
                if (sample == null || (previous < 0 ? sample.tick != 0 : sample.tick <= previous || sample.tick - previous > 10) ||
                    sample.models == null) throw new InvalidDataException("Invalid private frame.");
                foreach (var entity in sample.models)
                {
                    if (entity == null || entity.side < 0 || entity.side > 1) throw new InvalidDataException("Unexpected unit.");
                    entity.visibleToMask = 3;
                    if (entity.shortLabel == null) entity.shortLabel = "";
                    entity.label = entity.shortLabel;
                }
                var frame = new ObserverFrame
                {
                    type = "observer-frame", protocolVersion = 1, tick = sample.tick, durationTicks = Math.Max(total, 1),
                    staticTerrainKnown = true, terrain = terrain, visibleToMask = visibility,
                    entities = sample.models, scoreHalfPoints = sample.scores
                };
                frame.Validate();
                while (frames.Count < sample.tick)
                    frames.Add(ObserverMotion.Between(frames[previous], frame, frames.Count, data.ownSide));
                frames.Add(frame);
                previous = sample.tick;
            }
            Frames.Clear();
            Frames.AddRange(frames);
            TicksPerSecond = 10;
            Seek(0);
            Playing = false;
        }

        public readonly List<ObserverFrame> Frames = new List<ObserverFrame>();
        public int Index
        {
            get; private set;
        }
        public int SeekVersion { get; private set; }
        public bool Playing;
        public float Speed = 1;
        public int TicksPerSecond = 10;
        private double elapsed;
        public float Fraction { get { return (float)elapsed; } }
        public ObserverFrame Current
        {
            get
            {
                return Frames[Index];
            }
        }

        public void Load(string text)
        {
            var header = JsonUtility.FromJson<RecordingHeader>(text)?.type;
            if (header == "tsr-view-replay-v1")
            {
                LoadOwn(text);
                return;
            }
            if (header == "relay-replay")
            {
                LoadRelay(text);
                return;
            }
            var pending = new List<ObserverFrame>();
            var data = JsonUtility.FromJson<ObserverRecording>(text);
            if (data == null || data.type != "observer-recording" || data.replayVersion != 1 ||
                data.ticksPerSecond <= 0 || data.frames == null || data.frames.Length == 0 || data.frames.Length > 9001)
                throw new InvalidDataException("Unsupported observer recording.");
            foreach (var frame in data.frames)
            {
                if (frame == null)
                    throw new InvalidDataException("Missing observer frame.");
                frame.Validate();
                frame.ReuseUnchangedMap(pending.Count == 0 ? null : pending[pending.Count - 1]);
                pending.Add(frame);
            }
            for (int i = 0; i < pending.Count; i++)
                if (pending[i].tick != i)
                    throw new InvalidDataException("Recording must contain each tick from zero.");
            Frames.Clear();
            Frames.AddRange(pending);
            TicksPerSecond = data.ticksPerSecond;
            Seek(0);
            Playing = false;
        }
        public void LoadBootstrap(string path)
        {
            var pending = new List<ObserverFrame>();
            var emptyTerrain = new int[96 * 96];
            var hidden = new int[96 * 96];
            BootstrapReplayHeader header;
            using (var reader = File.OpenText(path))
                header = JsonUtility.FromJson<BootstrapReplayHeader>(reader.ReadLine());
            foreach (var snapshot in BootstrapReplayReader.ReadSnapshots(path))
                pending.Add(new ObserverFrame
                {
                    protocolVersion = 1,
                    type = "observer-frame",
                    tick = snapshot.tick,
                    durationTicks = header.config.durationTicks,
                    scoreHalfPoints = snapshot.scoreHalfPoints,
                    terrain = emptyTerrain,
                    visibleToMask = hidden,
                    rulesVersion = snapshot.rulesVersion
                });
            Frames.Clear();
            Frames.AddRange(pending);
            TicksPerSecond = header.config.ticksPerSecond;
            Seek(0);
            Playing = false;
        }
        public void LoadRelay(string text)
        {
            foreach (int tick in LoadSteps(text)) { }
        }
        public IEnumerable<int> LoadSteps(string text)
        {
            if (JsonUtility.FromJson<RecordingHeader>(text)?.type != "relay-replay")
            {
                Load(text);
                yield break;
            }
            var recording = JsonUtility.FromJson<RelayRecording>(text);
            if (recording == null || recording.config == null || recording.map == null)
                throw new InvalidDataException("Missing relay replay configuration or map.");
            var builder = new ObserverSnapshotBuilder(recording.config, recording.map);
            var pending = new List<ObserverFrame>();
            foreach (var engine in RelayReplay.VerifiedSteps(recording))
            {
                var frame = builder.Create(engine.GetSnapshot());
                frame.Validate();
                frame.ReuseUnchangedMap(pending.Count == 0 ? null : pending[pending.Count - 1]);
                pending.Add(frame);
                yield return frame.tick;
            }
            if (recording.forfeit)
            {
                var finalFrame = pending[pending.Count - 1];
                finalFrame.eventText = "Forfeit side=" + recording.faultSide + " " + recording.terminationReason;
                finalFrame.matchSummary = (recording.faultSide == 2 ? "双方" : recording.faultSide == 0 ? "红方" : "蓝方") + " AI 故障 · 对局结束";
            }
            Frames.Clear(); Frames.AddRange(pending);
            TicksPerSecond = 10; Seek(0); Playing = false;
        }
        public void Seek(int index)
        {
            Index = Math.Max(0, Math.Min(index, Frames.Count - 1));
            elapsed = 0;
            SeekVersion++;
        }
        public void Step()
        {
            Playing = false;
            Seek(Index + 1);
        }
        public void Advance(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || float.IsNaN(Speed) || float.IsInfinity(Speed) || Speed <= 0)
                throw new ArgumentOutOfRangeException("seconds");
            if (!Playing || Frames.Count == 0)
                return;
            elapsed += seconds * Speed * TicksPerSecond;
            int steps = (int)Math.Min(elapsed, Frames.Count - 1 - Index);
            elapsed -= steps;
            Index += steps;
            if (Index == Frames.Count - 1)
            {
                elapsed = 0;
                Playing = false;
            }
        }
    }
}
