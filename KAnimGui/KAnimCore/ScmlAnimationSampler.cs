using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace KAnimGui.KAnimCore;

public static partial class ScmlToKanimExporter
{
    internal sealed record SamplingOptions(bool Interpolate, bool Debone);

    private readonly record struct Pose(float X, float Y, float Angle, float ScaleX, float ScaleY, float Alpha,
        float PivotOffsetX, float PivotOffsetY)
    {
        public static Pose Read(XElement node, ScmlFile? file)
        {
            float Number(string name, float fallback = 0)
            {
                if (node.Attribute(name) is not { } attr) return fallback;
                if (float.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && float.IsFinite(value)) return value;
                throw new InvalidDataException($"<{node.Name}> 的 {name} 数值无效：{attr.Value}。");
            }
            // Interpolate offsets relative to the sprite's own pivot. Switching images
            // with different default pivots must not introduce any translation.
            return new(Number("x"), Number("y"), Number("angle"), Number("scale_x", 1), Number("scale_y", 1), Number("a", 1),
                file == null ? 0 : file.PivotX - Number("pivot_x", file.PivotX),
                file == null ? 0 : file.PivotY - Number("pivot_y", file.PivotY));
        }

        public Pose Blend(Pose next, float t, int spin)
        {
            float Lerp(float a, float b) => a + (b - a) * t;
            var delta = spin == 0 ? 0 : next.Angle - Angle;
            if (spin > 0 && delta < 0) delta += 360 * MathF.Ceiling(-delta / 360);
            if (spin < 0 && delta > 0) delta -= 360 * MathF.Ceiling(delta / 360);
            return new(Lerp(X, next.X), Lerp(Y, next.Y), Angle + delta * t,
                Lerp(ScaleX, next.ScaleX), Lerp(ScaleY, next.ScaleY), Lerp(Alpha, next.Alpha),
                Lerp(PivotOffsetX, next.PivotOffsetX), Lerp(PivotOffsetY, next.PivotOffsetY));
        }

        public Pose Under(Pose parent)
        {
            var (sin, cos) = MathF.SinCos(parent.Angle * MathF.PI / 180);
            var x = X * parent.ScaleX;
            var y = Y * parent.ScaleY;
            // Spriter reverses child rotation when exactly one parent axis is mirrored.
            var rotation = parent.ScaleX * parent.ScaleY < 0 ? -Angle : Angle;
            return new(parent.X + x * cos - y * sin, parent.Y + x * sin + y * cos,
                parent.Angle + rotation, ScaleX * parent.ScaleX, ScaleY * parent.ScaleY, Alpha * parent.Alpha,
                PivotOffsetX, PivotOffsetY);
        }

        public Pose WithFilePivot(ScmlFile file)
        {
            if (PivotOffsetX == 0 && PivotOffsetY == 0) return this;
            var (sin, cos) = MathF.SinCos(Angle * MathF.PI / 180);
            var dx = PivotOffsetX * file.Width * ScaleX;
            var dy = PivotOffsetY * file.Height * ScaleY;
            return this with { X = X + dx * cos - dy * sin, Y = Y + dx * sin + dy * cos };
        }
    }

    private readonly record struct TimeCurve(string Type, double C1, double C2, double C3, double C4)
    {
        public static TimeCurve Read(XElement key, bool interpolate)
        {
            var type = interpolate ? GetAttr(key, "curve_type", "linear") : "linear";
            if (type is "linear" or "instant") return new(type, 0, 0, 0, 0);
            if (type is not ("quadratic" or "cubic" or "quartic" or "quintic" or "bezier"))
                throw new InvalidDataException($"暂不支持插值曲线 {type}。");
            double Control(string name)
            {
                if (key.Attribute(name) is not { } attr) return 0;
                if (double.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && double.IsFinite(value)) return value;
                throw new InvalidDataException($"曲线 {type} 的控制点 {name} 无效。");
            }
            var curve = new TimeCurve(type, Control("c1"), Control("c2"), Control("c3"), Control("c4"));
            if (type == "bezier" && (curve.C1 is < 0 or > 1 || curve.C3 is < 0 or > 1))
                throw new InvalidDataException("bezier 时间控制点 c1、c3 必须在 0 到 1 之间。");
            return curve;
        }

        public double Evaluate(double t)
        {
            if (t <= 0 || t >= 1 || Type == "linear") return t;
            if (Type == "instant") return 0;
            if (Type == "bezier")
            {
                // SCML's bezier controls are (x1,y1,x2,y2), not four y values.
                double lo = 0, hi = 1;
                for (var i = 0; i < 32; i++)
                {
                    var u = (lo + hi) * .5;
                    if (Cubic(u, C1, C3) < t) lo = u;
                    else hi = u;
                }
                return Cubic((lo + hi) * .5, C2, C4);
            }
            var degree = Type switch { "quadratic" => 2, "cubic" => 3, "quartic" => 4, _ => 5 };
            Span<double> values = stackalloc double[] { 0, C1, C2, C3, C4, 1 };
            values[degree] = 1;
            for (var n = degree; n > 0; n--)
                for (var j = 0; j < n; j++) values[j] += (values[j + 1] - values[j]) * t;
            return values[0];
        }

        private static double Cubic(double t, double a, double b) =>
            t * (3 * (1 - t) * ((1 - t) * a + t * b) + t * t);
    }

    private sealed class ScmlAnimationSampler
    {
        private sealed record TrackKey(int Time, int Spin, ScmlFile? File, Pose Value, TimeCurve Curve);
        private sealed record Binding(int Parent, TrackKey Key, TrackKey? Next, string Layer);
        private sealed record MainKey(int Time, TimeCurve Curve, Dictionary<int, Binding> Bones, Binding[] Objects);

        private readonly bool interpolate;
        private readonly bool loop;
        private readonly MainKey[] mainline;
        private readonly int length;
        private readonly double step;
        public float Rate => (float)(1000 / step);

        public ScmlAnimationSampler(XElement animation, SamplingOptions options, IReadOnlyDictionary<int, ScmlFile> files)
        {
            interpolate = options.Interpolate;
            loop = GetAttr(animation, "looping", "true") is not ("false" or "0");
            var main = animation.Element("mainline")
                ?? throw new InvalidDataException($"动画 {GetAttr(animation, "name", "")} 缺少 <mainline>。");
            var keys = main.Elements("key").OrderBy(Time).ToArray();
            if (keys.Length == 0) throw new InvalidDataException("动画 <mainline> 没有关键帧。");
            length = Integer(animation, "length", 0);
            var interval = Integer(animation, "interval", 0);
            if (!interpolate && animation.Attribute("interval") == null)
                interval = keys.Length > 1 ? Math.Max(1, Time(keys[1]) - Time(keys[0])) : length > 0 ? length : 1000;
            // Match the integer millisecond grid used by KAnim SCML exports.
            step = interval > 0 ? interval : 33;
            if (interpolate && (length <= 0 || Math.Ceiling(length / step) > 100000))
                throw new InvalidDataException("插值需要有效的动画长度，且单个动画不能超过 100000 帧。");

            // IDs are sparse in exported projects. Use time only to select successors,
            // never to infer which key is referenced by an object_ref or bone_ref.
            var tracks = new Dictionary<(int, int), (TrackKey Key, TrackKey? Next, string Layer)>();
            var timelines = new HashSet<int>();
            var names = new HashSet<string>();
            foreach (var timeline in animation.Elements("timeline"))
            {
                var id = Integer(timeline, "id");
                if (!timelines.Add(id)) throw new InvalidDataException($"时间轴编号重复：{id}。");
                var name = GetAttr(timeline, "name", "");
                if (string.IsNullOrWhiteSpace(name)) name = $"图层 {id}";
                var layer = name;
                for (var n = 2; !names.Add(layer); n++) layer = $"{name} ({n})";
                var track = timeline.Elements("key").OrderBy(Time)
                    .Select(k => (Id: Integer(k, "id"), Key: ReadKey(k, files))).ToArray();
                for (var i = 0; i < track.Length; i++)
                {
                    var next = i + 1 < track.Length ? track[i + 1].Key : loop && i > 0 ? track[0].Key : null;
                    if (!tracks.TryAdd((id, track[i].Id), (track[i].Key, next, layer)))
                        throw new InvalidDataException($"时间轴 {id} 的关键帧编号重复：{track[i].Id}。");
                }
            }

            Binding Bind(XElement reference)
            {
                var timeline = Integer(reference, "timeline");
                var key = Integer(reference, "key");
                if (!tracks.TryGetValue((timeline, key), out var track) ||
                    (track.Key.File == null) != (reference.Name == "bone_ref"))
                    throw new InvalidDataException($"<{reference.Name}> 引用的 timeline={timeline}, key={key} 不存在或类型不符。");
                var parent = Integer(reference, "parent", -1, -1);
                if (parent >= 0 && !options.Debone)
                    throw new InvalidDataException("工程包含骨骼绑定，请勾选“去骨骼”后转换。");
                return new(parent, track.Key, track.Next, track.Layer);
            }

            // Validate every reference up front, including keys shorter than one output frame.
            mainline = keys.Select(key =>
            {
                var bones = new Dictionary<int, Binding>();
                foreach (var bone in key.Elements("bone_ref"))
                {
                    var id = Integer(bone, "id");
                    if (!bones.TryAdd(id, Bind(bone))) throw new InvalidDataException($"骨骼编号重复：{id}。");
                }
                var objects = key.Elements("object_ref").OrderByDescending(r => Integer(r, "z_index", 0, int.MinValue))
                    .Select(Bind).ToArray();
                foreach (var binding in bones.Values.Concat(objects))
                    if (binding.Parent >= 0 && !bones.ContainsKey(binding.Parent))
                        throw new InvalidDataException($"找不到父骨骼 {binding.Parent}。");
                return new MainKey(Time(key), TimeCurve.Read(key, interpolate), bones, objects);
            }).ToArray();
        }

        private static int Time(XElement key) => Integer(key, "time", 0);

        private static int Integer(XElement node, string name, int? fallback = null, int minimum = 0)
        {
            var attr = node.Attribute(name);
            if (attr == null && fallback.HasValue) return fallback.Value;
            if (int.TryParse(attr?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= minimum)
                return value;
            throw new InvalidDataException($"<{node.Name}> 缺少或无效的 {name}：{attr?.Value}。");
        }

        private TrackKey ReadKey(XElement key, IReadOnlyDictionary<int, ScmlFile> files)
        {
            ScmlFile? file = null;
            var node = key.Element("bone");
            if (node == null)
            {
                node = key.Element("object") ?? throw new InvalidDataException("时间轴关键帧缺少 object 或 bone。");
                var id = Integer(node, "file");
                if (!files.TryGetValue(id, out file)) throw new InvalidDataException($"图片引用 file={id} 不存在。");
            }
            var spin = Integer(key, "spin", 1, -1);
            if (spin > 1) throw new InvalidDataException("spin 只能为 -1、0 或 1。");
            return new(Time(key), spin, file, Pose.Read(node, file), TimeCurve.Read(key, interpolate));
        }

        public IEnumerable<List<(int File, Pose Transform, string Layer)>> Frames()
        {
            if (!interpolate)
            {
                foreach (var key in mainline) yield return Sample(key, key.Time);
                yield break;
            }

            var active = -1;
            for (var i = 0; i * step < length; i++)
            {
                var time = i * step;
                while (active + 1 < mainline.Length && mainline[active + 1].Time <= time) active++;
                if (active < 0 && !loop) { yield return []; continue; }
                var key = active < 0 ? mainline[^1] : mainline[active];
                if (active < 0) time += length;
                var end = active >= 0 && active + 1 < mainline.Length ? mainline[active + 1].Time
                    : loop ? (double)length + mainline[0].Time : length;
                // Warp time once for the mainline, then apply each track's local curve.
                var duration = end - key.Time;
                var adjusted = duration > 0 ? key.Time + duration * key.Curve.Evaluate((time - key.Time) / duration) : time;
                yield return Sample(key, adjusted);
            }
        }

        private List<(int, Pose, string)> Sample(MainKey key, double time)
        {
            var objects = new List<(int, Pose, string)>(key.Objects.Length);
            var resolved = new Dictionary<int, Pose>();

            Pose Resolve(Binding binding, int depth = 0)
            {
                var local = ReadPose(binding, time);
                var parent = binding.Parent;
                if (parent < 0) return local;
                if (!resolved.TryGetValue(parent, out var transform))
                {
                    if (depth >= Math.Min(256, key.Bones.Count)) throw new InvalidDataException("骨骼引用成环或层级过深。");
                    transform = Resolve(key.Bones[parent], depth + 1);
                    resolved.Add(parent, transform);
                }
                return local.Under(transform);
            }

            foreach (var binding in key.Objects)
            {
                var file = binding.Key.File!;
                objects.Add((file.Id, Resolve(binding).WithFilePivot(file), binding.Layer));
            }
            return objects;
        }

        private Pose ReadPose(Binding binding, double time)
        {
            var key = binding.Key;
            if (!interpolate || binding.Next is not { } next) return key.Value;
            double end = next.Time;
            if (end < key.Time)
            {
                end += length;
                if (time < key.Time) time += length;
            }
            if (end <= key.Time) return key.Value;
            var t = Math.Clamp((time - key.Time) / (end - key.Time), 0, 1);
            return key.Value.Blend(next.Value, (float)key.Curve.Evaluate(t), key.Spin);
        }
    }
}
