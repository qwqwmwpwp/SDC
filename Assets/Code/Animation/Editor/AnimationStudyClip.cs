using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
}

internal struct StudyPose
{
    public Vector3 position, scale;
    public Quaternion rotation;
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
    public StudyPose[] pose;
    public bool[] visible;
    public float[] shapes;
    public StudyLayer[] layers;
}

internal sealed class AnimationStudyClip
{
    internal readonly List<StudyRig> rigs = new List<StudyRig>();
    internal readonly List<StudyFrame> frames = new List<StudyFrame>();
    internal double Duration => frames.Count == 0 ? 0d : frames[frames.Count - 1].time;

    // 仅消除首帧的水平朝向，不能抵消模型挂载时的俯仰和侧倾。
    internal Quaternion InverseHeading
    {
        get
        {
            var forward = frames[0].pose[0].rotation * Vector3.forward;
            forward.y = 0f;
            return forward.sqrMagnitude < 1e-6f ? Quaternion.identity :
                Quaternion.Inverse(Quaternion.LookRotation(forward));
        }
    }

    // 某一帧的渲染数据无效时仍能保存之前的采样。先校验，再发布新布局和帧。
    internal void Append(StudyRig layout, StudyFrame frame)
    {
        bool changed = rigs.Count == 0 || rigs[rigs.Count - 1] != layout;
        if (changed) CheckRig(layout);
        CheckFrame(layout, frame, Duration);
        if (changed) rigs.Add(layout);
        frame.rig = rigs.Count - 1;
        frames.Add(frame);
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
                    CheckRig(rig);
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
        using var file = File.OpenRead(path);
        using var header = new BinaryReader(file, Encoding.UTF8, true);
        if (header.ReadInt32() != Signature || header.ReadInt32() != Version)
            throw new InvalidDataException("请选择新版 .poseclip 姿势录像。");
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var input = new BinaryReader(new BufferedStream(gzip, 65536));
        var clip = new AnimationStudyClip();
        int layouts = input.ReadInt32();
        if (layouts < 1) throw new InvalidDataException("录像缺少骨架信息。");
        for (int i = 0; i < layouts; i++)
        {
            int length = input.ReadInt32();
            if (length <= 0 || length > 16 * 1024 * 1024) throw new InvalidDataException("骨架记录长度异常。");
            byte[] bytes = input.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            var rig = JsonUtility.FromJson<StudyRig>(Encoding.UTF8.GetString(bytes));
            CheckRig(rig);
            clip.rigs.Add(rig);
        }
        int count = input.ReadInt32();
        if (count < 1) throw new InvalidDataException("录像没有姿势采样。");
        for (int i = 0; i < count; i++)
        {
            var frame = clip.ReadFrame(input);
            CheckFrame(clip.rigs[frame.rig], frame, clip.Duration);
            clip.frames.Add(frame);
        }
        if (input.ReadInt32() != Signature || input.BaseStream.ReadByte() != -1)
            throw new InvalidDataException("录像结尾不完整或含多余数据。");
        return clip;
    }

    private static void CheckRig(StudyRig rig)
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
        }
    }

    private static int ShapeCount(StudyRig rig)
    {
        int count = 0;
        foreach (var part in rig.renderers) count = checked(count + part.shapeCount);
        return count;
    }

    private StudyRig Layout(int id) => (uint)id < rigs.Count ? rigs[id] :
        throw new InvalidDataException("录像引用了未知骨架。");

    private static void CheckFrame(StudyRig rig, StudyFrame frame, double previous)
    {
        if (!double.IsFinite(frame.time) || frame.time < previous || frame.pose.Length != rig.nodes.Length ||
            frame.layers.Length != rig.layers.Length || frame.visible.Length != rig.renderers.Length ||
            frame.shapes.Length != ShapeCount(rig))
            throw new InvalidDataException($"源帧 {frame.sourceFrame} 的时间或姿势数量不一致。");
        foreach (var pose in frame.pose)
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
    }

    private static void WriteFrame(BinaryWriter writer, StudyFrame frame)
    {
        writer.Write(frame.time);
        writer.Write(frame.sourceFrame);
        writer.Write(frame.rig);
        foreach (var pose in frame.pose)
        {
            WriteVector(writer, pose.position);
            var q = pose.rotation;
            writer.Write(q.x);
            writer.Write(q.y);
            writer.Write(q.z);
            writer.Write(q.w);
            WriteVector(writer, pose.scale);
        }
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

    private StudyFrame ReadFrame(BinaryReader reader)
    {
        var frame = new StudyFrame { time = reader.ReadDouble(), sourceFrame = reader.ReadInt32(), rig = reader.ReadInt32() };
        var rig = Layout(frame.rig);
        frame.pose = new StudyPose[rig.nodes.Length];
        for (int i = 0; i < frame.pose.Length; i++)
        {
            frame.pose[i].position = ReadVector(reader);
            frame.pose[i].rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            frame.pose[i].scale = ReadVector(reader);
        }
        frame.visible = new bool[rig.renderers.Length];
        for (int i = 0; i < frame.visible.Length; i++) frame.visible[i] = reader.ReadBoolean();
        frame.shapes = new float[ShapeCount(rig)];
        for (int i = 0; i < frame.shapes.Length; i++) frame.shapes[i] = reader.ReadSingle();
        frame.layers = new StudyLayer[rig.layers.Length];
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
            layer.clips = new StudyMotion[reader.ReadUInt16()];
            for (int j = 0; j < layer.clips.Length; j++)
                layer.clips[j] = new StudyMotion { name = reader.ReadString(), weight = reader.ReadSingle(), next = reader.ReadBoolean() };
        }
        return frame;
    }

    private static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.x);
        writer.Write(vector.y);
        writer.Write(vector.z);
    }

    private static Vector3 ReadVector(BinaryReader reader) =>
        new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
