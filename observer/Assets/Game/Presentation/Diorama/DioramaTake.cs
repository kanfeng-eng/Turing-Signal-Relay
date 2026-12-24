using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace TuringSignalRelay
{
    [Serializable]
    public sealed class DioramaTake
    {
        public ObserverFrame[] frames;
        public ObserverFrame unbuilt;

        public static DioramaTake Load()
        {
            var bytes = Resources.Load<TextAsset>("Relay3D_Diorama/BridgeTake");
            using (var data = new MemoryStream(bytes.bytes))
            using (var zip = new GZipStream(data, CompressionMode.Decompress))
            using (var reader = new StreamReader(zip))
                return JsonUtility.FromJson<DioramaTake>(reader.ReadToEnd());
        }
    }
}
