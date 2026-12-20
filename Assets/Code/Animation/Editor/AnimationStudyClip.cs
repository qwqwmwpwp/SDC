using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

// 预览只解析网格和材质子资源，姿势、蒙皮绑定及切换信息均随录像保存。
[Serializable]
internal struct StudyAsset
{
    public string guid;
    public long id;
}

[Serializable]
internal sealed class StudyRenderer
{
    public int node, rootBone, shapeCount;
    public bool skinned;
    public int[] bones;
    public StudyAsset mesh;
    public StudyAsset[] materials;
}

[Serializable]
internal sealed class StudyRig
{
    public string[] nodes, layers;
    public int[] parents;
    public StudyRenderer[] renderers;
    [NonSerialized] internal int shapeCount;
}

// 与 .poseclip v1 一致，按位置、四元数、缩放连续写入十个单精度数。
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct StudyPose
{
    public Vector3 position;
    public Quaternion rotation;
    public Vector3 scale;
}

internal struct StudyMotion
{
    public string name;
    public float weight;
    public bool next;
}

internal struct StudyLayer
{
    public int current, next;
    public float weight, phase, nextPhase, progress;
    public bool transition;
    public StudyMotion[] clips;
}

// 0 号节点保存世界位置、旋转和缩放，其余节点存相对父级的局部 TRS。时间从首帧起算。
internal sealed class StudyFrame
{
    public double time;
    public int sourceFrame, rig;
    public StudyPose root;
    public long offset;
    public bool[] visible;
    public float[] shapes;
    public StudyLayer[] layers;
}

internal sealed class AnimationStudyClip : IDisposable
{
    internal readonly List<StudyRig> rigs = new List<StudyRig>();
    internal readonly List<StudyFrame> frames = new List<StudyFrame>();
    internal double Duration => frames.Count == 0 ? 0d : frames[frames.Count - 1].time;

    // 仅消除首帧的水平朝向，不能抵消模型挂载时的俯仰和侧倾。
    internal Quaternion InverseHeading
    {
        get
        {
            var forward = frames[0].root.rotation * Vector3.forward;
            forward.y = 0f;
            return forward.sqrMagnitude < 1e-6f ? Quaternion.identity :
                Quaternion.Inverse(Quaternion.LookRotation(forward));
        }
    }

    // 根位姿和切换索引常驻，整套骨骼只保留一帧缓冲。临时文件随录像关闭自动删除。
    private FileStream poses;
    private byte[] buffer;
    public void Dispose() => poses?.Dispose();

    internal Span<StudyPose> PoseBuffer(int count)
    {
        int size = checked(count * 10 * sizeof(float));
        if (buffer?.Length != size) buffer = new byte[size];
        return MemoryMarshal.Cast<byte, StudyPose>(buffer.AsSpan());
    }

    // 跳帧只读取目标帧，不回放前序动作。连续读取不重复定位磁盘。
    internal ReadOnlySpan<StudyPose> ReadPose(StudyFrame frame)
    {
        if (poses.Position != frame.offset) poses.Position = frame.offset;
        return ReadPose(poses, rigs[frame.rig].nodes.Length);
    }

    private ReadOnlySpan<StudyPose> ReadPose(Stream source, int count)
    {
        var result = PoseBuffer(count);
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = source.Read(buffer, offset, buffer.Length - offset);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
        return result;
    }

    // 文件头独立于控制器和动作编号。少量拓扑用 JSON，逐帧浮点值用无损压缩的二进制流。
    internal const string Extension = "poseclip";
    private const int Signature = 0x45534F50; // POSE
    private const int Version = 1;

    internal void Save(string path)
    {
        if (frames.Count == 0) throw new InvalidOperationException("录像尚无完整采样。");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var header = new BinaryWriter(file, Encoding.UTF8, true))
            {
                header.Write(Signature);
                header.Write(Version);
                header.Flush();
                using var gzip = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest, true);
                using var output = new BinaryWriter(new BufferedStream(gzip, 65536));
                output.Write(rigs.Count);
                foreach (var rig in rigs)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(rig));
                    output.Write(bytes.Length);
                    output.Write(bytes);
                }
                output.Write(frames.Count);
                foreach (var frame in frames) WriteFrame(output, frame);
                output.Write(Signature);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static AnimationStudyClip Load(string path)
    {
        var clip = new AnimationStudyClip();
        try
        {
            using var file = File.OpenRead(path);
            using var header = new BinaryReader(file, Encoding.UTF8, true);
            if (header.ReadInt32() != Signature || header.ReadInt32() != Version)
                throw new InvalidDataException("请选择新版 .poseclip 姿势录像。");
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var input = new BinaryReader(new BufferedStream(gzip, 65536));
            clip.Read(input);
            return clip;
        }
        catch
        {
            clip.Dispose();
            throw;
        }
    }

    private void Read(BinaryReader input)
    {
        int layouts = input.ReadInt32();
        if (layouts < 1) throw new InvalidDataException("录像缺少骨架信息。");
        for (int i = 0; i < layouts; i++)
        {
            int length = input.ReadInt32();
            if (length <= 0 || length > 16 * 1024 * 1024) throw new InvalidDataException("骨架记录长度异常。");
            byte[] bytes = input.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            AddRig(JsonUtility.FromJson<StudyRig>(Encoding.UTF8.GetString(bytes)));
        }
        int count = input.ReadInt32();
        if (count < 1) throw new InvalidDataException("录像没有姿势采样。");
        var labels = new Dictionary<string, string>();
        for (int i = 0; i < count; i++) Append(ReadFrame(input, labels));
        if (input.ReadInt32() != Signature || input.BaseStream.ReadByte() != -1)
            throw new InvalidDataException("录像结尾不完整或含多余数据。");
    }

    // 采集和读文件都在登记新骨架时检查一次布局，后续按同一份数量分配各帧。
    internal void AddRig(StudyRig rig)
    {
        if (rig?.nodes == null || rig.nodes.Length == 0 || rig.parents?.Length != rig.nodes.Length ||
            rig.parents[0] != -1 || rig.layers == null || rig.renderers == null)
            throw new InvalidDataException("录像骨架或动画层信息不完整。");
        for (int i = 1; i < rig.nodes.Length; i++)
            if ((uint)rig.parents[i] >= i) throw new InvalidDataException("录像骨骼父子关系无效。");
        foreach (var part in rig.renderers)
        {
            if (part == null || (uint)part.node >= rig.nodes.Length || part.rootBone < -1 ||
                part.rootBone >= rig.nodes.Length || part.bones == null || part.materials == null ||
                (uint)part.shapeCount > 65535)
                throw new InvalidDataException("录像的网格绑定无效。");
            foreach (var bone in part.bones)
                if (bone < -1 || bone >= rig.nodes.Length) throw new InvalidDataException("录像的蒙皮索引无效。");
            rig.shapeCount = checked(rig.shapeCount + part.shapeCount);
        }
        rigs.Add(rig);
    }

    internal StudyFrame BeginFrame(double time, int sourceFrame, int id)
    {
        if ((uint)id >= rigs.Count) throw new InvalidDataException("录像引用了未知骨架。");
        if (!double.IsFinite(time) || time < Duration) throw new InvalidDataException($"源帧 {sourceFrame} 时间无效。");
        var rig = rigs[id];
        return new StudyFrame
        {
            time = time, sourceFrame = sourceFrame, rig = id,
            visible = new bool[rig.renderers.Length], layers = new StudyLayer[rig.layers.Length],
            shapes = rig.shapeCount == 0 ? Array.Empty<float>() : new float[rig.shapeCount]
        };
    }

    // 只把校验并写入成功的完整帧加入索引。采集出错时仍能保存之前的录像。
    internal void Append(StudyFrame frame)
    {
        var values = MemoryMarshal.Cast<byte, StudyPose>(buffer.AsSpan());
        if (values.Length != rigs[frame.rig].nodes.Length) throw new InvalidDataException("录像的骨骼数量不匹配。");
        foreach (var pose in values)
        {
            float norm = Quaternion.Dot(pose.rotation, pose.rotation);
            if (!float.IsFinite(pose.position.sqrMagnitude) || !float.IsFinite(pose.scale.sqrMagnitude) ||
                !float.IsFinite(norm) || norm < 1e-8f) throw new InvalidDataException("录像包含无效骨骼姿势。");
        }
        foreach (var weight in frame.shapes)
            if (!float.IsFinite(weight)) throw new InvalidDataException("录像包含无效表情权重。");
        foreach (var layer in frame.layers)
        {
            if (!float.IsFinite(layer.phase) || !float.IsFinite(layer.nextPhase) ||
                !float.IsFinite(layer.weight) || !float.IsFinite(layer.progress) || layer.clips.Length > 65535)
                throw new InvalidDataException("录像包含无效的动画层信息。");
            foreach (var motion in layer.clips)
                if (!float.IsFinite(motion.weight)) throw new InvalidDataException("录像包含无效片段权重。");
        }

        poses ??= new FileStream(UnityEditor.FileUtil.GetUniqueTempPathInProject(),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        frame.root = values[0];
        frame.offset = poses.Position;
        poses.Write(buffer, 0, buffer.Length);
        frames.Add(frame);
    }

    private void WriteFrame(BinaryWriter writer, StudyFrame frame)
    {
        writer.Write(frame.time);
        writer.Write(frame.sourceFrame);
        writer.Write(frame.rig);
        ReadPose(frame);
        writer.Write(buffer);
        foreach (var visible in frame.visible) writer.Write(visible);
        foreach (var value in frame.shapes) writer.Write(value);
        foreach (var layer in frame.layers)
        {
            writer.Write(layer.current);
            writer.Write(layer.next);
            writer.Write(layer.weight);
            writer.Write(layer.phase);
            writer.Write(layer.nextPhase);
            writer.Write(layer.progress);
            writer.Write(layer.transition);
            writer.Write((ushort)layer.clips.Length);
            foreach (var motion in layer.clips)
            {
                writer.Write(motion.name ?? "");
                writer.Write(motion.weight);
                writer.Write(motion.next);
            }
        }
    }

    private StudyFrame ReadFrame(BinaryReader reader, Dictionary<string, string> labels)
    {
        var frame = BeginFrame(reader.ReadDouble(), reader.ReadInt32(), reader.ReadInt32());
        ReadPose(reader.BaseStream, rigs[frame.rig].nodes.Length);
        for (int i = 0; i < frame.visible.Length; i++) frame.visible[i] = reader.ReadBoolean();
        for (int i = 0; i < frame.shapes.Length; i++) frame.shapes[i] = reader.ReadSingle();
        for (int i = 0; i < frame.layers.Length; i++)
        {
            ref var layer = ref frame.layers[i];
            layer.current = reader.ReadInt32();
            layer.next = reader.ReadInt32();
            layer.weight = reader.ReadSingle();
            layer.phase = reader.ReadSingle();
            layer.nextPhase = reader.ReadSingle();
            layer.progress = reader.ReadSingle();
            layer.transition = reader.ReadBoolean();
            int count = reader.ReadUInt16();
            layer.clips = count > 0 ? new StudyMotion[count] : Array.Empty<StudyMotion>();
            for (int j = 0; j < layer.clips.Length; j++)
            {
                string text = reader.ReadString();
                if (!labels.TryGetValue(text, out string name)) labels.Add(text, name = text);
                layer.clips[j] = new StudyMotion { name = name, weight = reader.ReadSingle(), next = reader.ReadBoolean() };
            }
        }
        return frame;
    }
}
