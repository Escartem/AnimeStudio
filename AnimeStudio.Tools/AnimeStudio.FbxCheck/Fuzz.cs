using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnimeStudio.FbxCheck
{
    // random models for the cases games don't cover: odd scales, empty shapes, shared materials, clips without keys, names with symbols
    public sealed class Fuzz : IImported
    {
        private readonly Random random;
        private readonly bool rigid;
        private readonly List<ImportedFrame> frames = new();

        public ImportedFrame RootFrame { get; }
        public List<ImportedMesh> MeshList { get; } = new();
        public List<ImportedMaterial> MaterialList { get; } = new();
        public List<ImportedTexture> TextureList { get; } = new();
        public List<ImportedKeyframedAnimation> AnimationList { get; } = new();
        public List<ImportedMorph> MorphList { get; } = new();

        public Fuzz(int seed)
        {
            random = new Random(seed);
            rigid = seed / 8 % 2 == 0;
            RootFrame = Frame("Root");
            var count = random.Next(1, 12);
            for (var i = 0; i < count; i++)
                frames[random.Next(frames.Count)].AddChild(Frame(Name("Node", i)));

            for (var i = random.Next(4); i > 0; i--)
                TextureList.Add(new ImportedTexture(new MemoryStream(new byte[] { 1, 2, 3, (byte)i }), Name("Tex", i) + ".png"));
            for (var i = random.Next(4); i > 0; i--)
                MaterialList.Add(Material(Name("Mat", i)));
            foreach (var frame in frames.OrderBy(_ => random.Next()).Take(random.Next(1, 4)).ToList())
                MeshList.Add(Mesh(frame.Path));
            for (var i = random.Next(3); i > 0; i--)
                AnimationList.Add(Animation(Name("Clip", i)));
        }

        private bool Chance(double p) => random.NextDouble() < p;
        private float Value(float range) => Chance(0.2) ? 0 : (float)(random.NextDouble() * 2 - 1) * range;
        private Vector3 Vector(float range) => new(Value(range), Value(range), Value(range));
        private Color Color() => Chance(0.3) ? new Color(1, 1, 1, 1) : new Color(random.NextSingle(), random.NextSingle(), random.NextSingle(), 1);

        private string Name(string prefix, int i) => $"{prefix}{(Chance(0.2) ? " a.b" : "")}{(Chance(0.1) ? "\u00e9\u5b57" : "")}{(Chance(0.1) ? ":|x" : "")}{(i == 7 ? " \"q\" &quot;\r\n" : "")}_{i}";

        private Quaternion Rotation()
        {
            // whole quarter turns are where Euler angles have several answers
            if (Chance(0.4))
            {
                var axes = new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1) };
                var axis = axes[random.Next(3)];
                var half = random.Next(4) * Math.PI / 4;
                var s = (float)Math.Sin(half);
                return new Quaternion(axis.X * s, axis.Y * s, axis.Z * s, (float)Math.Cos(half));
            }
            var q = new[] { random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5 };
            var length = Math.Sqrt(q.Sum(x => x * x));
            return new Quaternion((float)(q[0] / length), (float)(q[1] / length), (float)(q[2] / length), (float)(q[3] / length));
        }

        private ImportedFrame Frame(string name)
        {
            var uniform = Value(3);
            var frame = new ImportedFrame
            {
                Name = name,
                LocalPosition = Vector(10),
                LocalRotation = Rotation(),
                LocalScale = Chance(0.5) || rigid && uniform == 0 ? Vector3.One : rigid || Chance(0.7) ? new Vector3(uniform, uniform, uniform) : Vector(3),
            };
            frames.Add(frame);
            return frame;
        }

        private ImportedMaterial Material(string name) => new()
        {
            Name = name,
            Diffuse = Color(),
            Ambient = Color(),
            Specular = Color(),
            Emissive = Color(),
            Reflection = Chance(0.3) ? new Color(0, 0, 0, 1) : Color(),
            Shininess = Chance(0.3) ? 20 : random.NextSingle() * 100,
            Transparency = Chance(0.5) ? 0 : random.NextSingle(),
            Textures = TextureList.Where(_ => Chance(0.6)).Select(x => new ImportedMaterialTexture
            {
                Name = x.Name,
                Dest = random.Next(-1, 4),
                Offset = new Vector2(Value(1), Value(1)),
                Scale = new Vector2(1, Value(2)),
            }).ToList(),
        };

        private ImportedMesh Mesh(string path)
        {
            var count = Chance(0.1) ? 0 : random.Next(3, 30);
            var mesh = new ImportedMesh
            {
                Path = path,
                hasNormal = Chance(0.8),
                hasTangent = Chance(0.5),
                hasColor = Chance(0.5),
                hasUV = Enumerable.Range(0, 8).Select(_ => Chance(0.3)).ToArray(),
                uvType = Enumerable.Range(0, 8).Select(_ => Chance(0.7) ? 0 : random.Next(0, 8)).ToArray(),
                VertexList = new List<ImportedVertex>(),
                SubmeshList = new List<ImportedSubmesh>(),
            };
            var skinned = Chance(0.6);
            if (skinned)
            {
                mesh.BoneList = frames.Where(_ => Chance(0.6)).Select(x => new ImportedBone
                {
                    Path = Chance(0.1) ? null : x.Path,
                    Matrix = Transpose(Matrix4x4.Scale(new Vector3(rigid ? 1 : 1 + random.NextSingle(), 1, 1)) * Matrix4x4.Rotate(Rotation()) * Matrix4x4.Translate(Vector(5))),
                }).ToList();
            }
            for (var i = 0; i < count; i++)
            {
                mesh.VertexList.Add(new ImportedVertex
                {
                    Vertex = Vector(5),
                    Normal = Vector(1),
                    Tangent = new Vector4(Value(1), Value(1), Value(1), 1),
                    Color = Color(),
                    UV = mesh.hasUV.Select(x => x ? new[] { Value(1), Value(1) } : null).ToArray(),
                    BoneIndices = skinned ? Enumerable.Range(0, 4).Select(_ => random.Next(0, 6)).ToArray() : null,
                    Weights = skinned ? Enumerable.Range(0, 4).Select(_ => Chance(0.3) ? 0 : random.NextSingle()).ToArray() : null,
                });
            }
            for (var i = random.Next(1, 5); i > 0; i--)
            {
                mesh.SubmeshList.Add(new ImportedSubmesh
                {
                    Material = MaterialList.Count == 0 || Chance(0.2) ? null : MaterialList[random.Next(MaterialList.Count)].Name,
                    FaceList = Enumerable.Range(0, count == 0 ? 0 : random.Next(0, 10)).Select(_ => new ImportedFace { VertexIndices = new[] { random.Next(count), random.Next(count), random.Next(count) } }).ToList(),
                });
            }
            if (count > 0 && Chance(0.5))
                MorphList.Add(Morph(mesh));
            return mesh;
        }

        private static Matrix4x4 Transpose(Matrix4x4 m)
        {
            var result = new Matrix4x4(new float[16]);
            for (var r = 0; r < 4; r++)
                for (var c = 0; c < 4; c++)
                    result[r, c] = m[c, r];
            return result;
        }

        private ImportedMorph Morph(ImportedMesh mesh) => new()
        {
            Path = mesh.Path,
            Channels = Enumerable.Range(0, random.Next(1, 5)).Select(c => new ImportedMorphChannel
            {
                Name = Name("Shape", c),
                KeyframeList = Enumerable.Range(1, random.Next(1, 3)).Select(k =>
                {
                    var hasNormals = Chance(0.6);
                    return new ImportedMorphKeyframe
                    {
                        Weight = 50 * k,
                        hasNormals = hasNormals,
                        VertexList = Enumerable.Range(0, mesh.VertexList.Count).Where(_ => Chance(0.3)).Select(v => new ImportedMorphVertex
                        {
                            Index = (uint)v,
                            Vertex = new ImportedVertex { Vertex = Chance(0.2) ? mesh.VertexList[v].Vertex : Vector(5), Normal = Chance(0.2) ? mesh.VertexList[v].Normal : Vector(1) },
                        }).ToList(),
                    };
                }).ToList(),
            }).ToList(),
        };

        private ImportedKeyframedAnimation Animation(string name)
        {
            var animation = new ImportedKeyframedAnimation { Name = name, SampleRate = Chance(0.5) ? 30 : 60, TrackList = new() };
            var start = Chance(0.3) ? random.NextSingle() : 0;
            List<ImportedKeyframe<T>> Keys<T>(Func<T> value) => Chance(0.3) ? new()
                : Enumerable.Range(0, random.Next(1, 8)).Select(i => new ImportedKeyframe<T>(start + i / 30f, value())).ToList();
            foreach (var frame in frames.Where(_ => Chance(0.6)))
            {
                var euler = Chance(0.2);
                animation.TrackList.Add(new ImportedAnimationKeyframedTrack
                {
                    Path = Chance(0.05) ? null : frame.Path,
                    Translations = Keys(() => Vector(5)),
                    Scalings = Keys(() => Vector(2)),
                    Rotations = euler ? new() : Keys(Rotation),
                    EulerRotations = euler ? Keys(() => new Vector3(Value(300), 0, 0)) : new(),
                });
            }
            foreach (var morph in MorphList)
                foreach (var channel in morph.Channels.Where(_ => Chance(0.6)))
                    animation.TrackList.Add(new ImportedAnimationKeyframedTrack { Path = morph.Path, BlendShape = new ImportedBlendShape { ChannelName = channel.Name, Keyframes = Keys(() => Value(100)) } });
            return animation;
        }
    }
}
