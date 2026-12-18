using System.IO;
using System.IO.Compression;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Arm = AFMediaBar.Classes.Services.Layout.TurntableArm;

namespace AFMediaBar.Views.Windows;

// The small card uses baked views. The enlarged pickup has independent yaw,
// cue lift and bearing joints, all in the same mm coordinates as the hit test.
internal sealed class TurntablePickup
{
    private static readonly Lazy<Model3DGroup[]> Parts = new(LoadParts);
    private static readonly Point3D Bearing = new(Arm.X, Arm.Y, 37);
    private readonly AxisAngleRotation3D _yaw = new(new(0,0,1),0);
    private readonly AxisAngleRotation3D _lift = new(new(1,0,0),0);
    private readonly AxisAngleRotation3D _tilt = new(new(1,0,0),0);
    private readonly DirectionalLight _key = new(Colors.White, new(.55,-.55,-1));
    private readonly DirectionalLight _bounce = new(Color.FromRgb(124,138,150), new(.85,.74,-.38));
    internal Color ReflectedLight { set => _bounce.Color = value; }
    internal Viewport3D View { get; }

    internal TurntablePickup(Point center, double pixelsPerMm, double width, double height)
    {
        var parts = Parts.Value;
        var moving = new Model3DGroup
        {
            Transform = new RotateTransform3D(_yaw, Bearing),
            Children =
            {
                parts[5],
                new Model3DGroup { Transform = new RotateTransform3D(_lift, Bearing), Children = { parts[6] } }
            }
        };
        var assembly = new Model3DGroup
        {
            Transform = new RotateTransform3D(_tilt, new Point3D(0,0,21)),
            Children = { parts[9], moving }
        };
        var world = new Model3DGroup
        {
            Children =
            {
                new AmbientLight(Color.FromRgb(112,111,110)), _key,
                new DirectionalLight(Color.FromRgb(190,177,155), new(-.9,.12,-.55)),
                _bounce, assembly
            }
        };
        var eye = new Point3D((width/2-center.X)/pixelsPerMm,(center.Y-height/2)/pixelsPerMm,800);
        View = new Viewport3D
        {
            Width = width, Height = height, IsHitTestVisible = false,
            Camera = new OrthographicCamera(eye, new(0,0,-1), new(0,1,0), width/pixelsPerMm)
                { NearPlaneDistance = 550, FarPlaneDistance = 1000 },
            Children = { new ModelVisual3D { Content = world } }
        };
    }

    internal void Pose(double yaw, double lift, double cosine, Point light)
    {
        _yaw.Angle = -yaw*180/Math.PI;
        _lift.Angle = -1.375*lift;
        _tilt.Angle = -Math.Acos(cosine)*180/Math.PI;
        _key.Direction = new(.58 - light.X*.32,-.61 - light.Y*.25,-1);
    }

    // studio.gz contains packed vertices (hundredths of a mm, signed normals,
    // joint, RGB and roughness) followed by a 16-bit triangle index buffer.
    private static Model3DGroup[] LoadParts()
    {
        var uri = new Uri("pack://application:,,,/AFMediaBar;component/Assets/Turntable/studio.gz");
        using var file = Application.GetResourceStream(uri).Stream;
        using var reader = new BinaryReader(new GZipStream(file,CompressionMode.Decompress));
        int count = reader.ReadInt32(), indices = reader.ReadInt32();
        var groups = Enumerable.Range(0,10).Select(_ => new Model3DGroup()).ToArray();
        var batches = new Dictionary<(int Id, Color Tint, byte Rough),MeshGeometry3D>();
        var lookup = new (MeshGeometry3D? Mesh, int Index)[count];
        for (int i=0; i<count; i++)
        {
            Point3D point = new(reader.ReadInt16()*.01,reader.ReadInt16()*.01,reader.ReadInt16()*.01);
            Vector3D normal = new(reader.ReadSByte()/127d,reader.ReadSByte()/127d,reader.ReadSByte()/127d);
            int joint = reader.ReadByte();
            var tint = Color.FromRgb(reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
            byte rough = reader.ReadByte();
            reader.ReadUInt16();
            if (joint is not (5 or 6 or 9)) continue;
            var key = (joint,tint,rough);
            if (!batches.TryGetValue(key,out var mesh)) batches[key] = mesh = new MeshGeometry3D();
            lookup[i] = (mesh,mesh.Positions.Count);
            mesh.Positions.Add(point);
            mesh.Normals.Add(normal);
        }
        for (int i=0; i<indices; i++)
        {
            var (mesh, index) = lookup[reader.ReadUInt16()];
            mesh?.TriangleIndices.Add(index);
        }
        foreach (var ((id,tint,rough), mesh) in batches)
        {
            var material = new MaterialGroup
            {
                Children =
                {
                    new DiffuseMaterial(new SolidColorBrush(tint)),
                    new SpecularMaterial(new SolidColorBrush(Color.FromRgb(250,235,208)), Math.Max(9,100-rough*.48))
                }
            };
            groups[id].Children.Add(new GeometryModel3D(mesh,material));
        }
        foreach (var group in groups) group.Freeze();
        return groups;
    }
}
