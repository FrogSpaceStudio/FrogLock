#:property PublishAot=false
#:package SkiaSharp

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SkiaSharp;

var root = FindRoot(Environment.CurrentDirectory);
var regular = Argument(args, "--unbounded-regular");
var bold = Argument(args, "--unbounded-bold");
var brand = Path.Combine(root, "tools", "brand");
var full = FullDrawing(Path.Combine(brand, "froglock.svg"));
var mini = SimpleDrawing(Path.Combine(brand, "froglock-mini.svg"));

var icon = Path.Combine(root, "src", "FrogLock.Desktop", "Assets", "Brand", "froglock.ico");
Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
File.WriteAllBytes(icon, Icon([(16, mini), (20, mini), (24, mini), (32, mini), (40, mini), (48, full), (64, full), (256, full)]));
Console.WriteLine($"{Path.GetRelativePath(root, icon)}: {new FileInfo(icon).Length} bytes");

var resources = Path.Combine(root, "src", "FrogLock.Desktop", "Theme", "Brand.axaml");
File.WriteAllText(resources, BrandResources(mini, Wordmark(bold, regular)), new UTF8Encoding(false));
Console.WriteLine($"{Path.GetRelativePath(root, resources)}: {new FileInfo(resources).Length} bytes");

static List<Layer> FullDrawing(string file)
{
    XNamespace svg = "http://www.w3.org/2000/svg";
    var layers = new List<Layer>();
    foreach (var path in XDocument.Load(file).Descendants(svg + "path"))
    {
        var shape = SKPath.ParseSvgPathData((string)path.Attribute("d")!);
        switch ((string?)path.Attribute("class"))
        {
            case "st1": layers.Add(new Layer(shape, Ink: true, Stroke: 1, Round: false)); break;
            case "st2": layers.Add(new Layer(shape, Ink: true, Stroke: 22, Round: true)); break;
            case "st0": layers.Add(new Layer(shape, Ink: false, Stroke: 0, Round: false)); break;
            default: break;
        }
    }

    return layers;
}

static Simple SimpleDrawing(string file)
{
    XNamespace svg = "http://www.w3.org/2000/svg";
    var document = XDocument.Load(file);
    static SKPath Parse(XElement element) => SKPath.ParseSvgPathData(Regex.Replace((string)element.Attribute("d")!, @"\s+", " ").Trim());
    var wisp = Parse(document.Descendants(svg + "path").Single(path => (string?)path.Attribute("id") == "anima-wisp"));
    var groups = document.Root!.Elements(svg + "g").ToList();
    var body = Parse(groups[0].Element(svg + "path")!);
    var face = groups[1].Elements(svg + "path").Select(Parse).ToList();
    return new Simple(body, wisp, face);
}

static byte[] Icon(IReadOnlyList<(int Size, object Drawing)> images)
{
    var pngs = images.Select(image => Render(image.Size, image.Drawing)).ToList();
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)images.Count);
    var offset = 6 + (16 * images.Count);
    for (var i = 0; i < images.Count; i++)
    {
        var size = images[i].Size;
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(pngs[i].Length);
        writer.Write(offset);
        offset += pngs[i].Length;
    }

    foreach (var png in pngs)
    {
        writer.Write(png);
    }

    return stream.ToArray();
}

static byte[] Render(int size, object drawing)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(size / 512f);
    using var black = new SKPaint { Color = SKColors.Black, IsAntialias = true };
    using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
    if (drawing is Simple simple)
    {
        canvas.DrawPath(simple.Ink(), black);
        canvas.DrawPath(simple.Paper(), white);
    }
    else
    {
        foreach (var layer in (List<Layer>)drawing)
        {
            var paint = layer.Ink ? black : white;
            canvas.DrawPath(layer.Shape, paint);
            if (layer.Stroke > 0)
            {
                canvas.DrawPath(Outline(layer.Shape, layer.Stroke, layer.Round), paint);
            }
        }
    }

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

static SKPath Outline(SKPath shape, float width, bool round)
{
    using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = round ? SKStrokeJoin.Round : SKStrokeJoin.Miter, StrokeMiter = 10 };
    var outline = new SKPath();
    stroke.GetFillPath(shape, outline);
    return outline;
}

static Wordmark Wordmark(string boldFile, string regularFile)
{
    using var boldFace = SKTypeface.FromFile(boldFile) ?? throw new InvalidOperationException($"no se puede leer {boldFile}");
    using var regularFace = SKTypeface.FromFile(regularFile) ?? throw new InvalidOperationException($"no se puede leer {regularFile}");
    using var boldFont = new SKFont(boldFace, 100);
    using var regularFont = new SKFont(regularFace, 100);
    var frog = boldFont.GetTextPath("Frog", new SKPoint(0, 0));
    var lockWord = regularFont.GetTextPath("Lock", new SKPoint(boldFont.MeasureText("Frog"), 0));
    var bounds = SKRect.Union(frog.TightBounds, lockWord.TightBounds);
    var shift = SKMatrix.CreateTranslation(-bounds.Left, -bounds.Top);
    frog.Transform(shift);
    lockWord.Transform(shift);
    return new Wordmark(frog, lockWord, Math.Ceiling(bounds.Width), Math.Ceiling(bounds.Height));
}

static string BrandResources(Simple frog, Wordmark wordmark)
{
    var text = new StringBuilder();
    text.AppendLine("<!--");
    text.AppendLine("  Generado por tools/brand-assets.cs: no se edita a mano.");
    text.AppendLine("  La rana del lateral es la versión simplificada del dibujo del propietario: la tinta (cuerpo, llama y su contorno)");
    text.AppendLine("  y, encima, el blanco (llama, ojos y boca), en un espacio de BrandFrogExtent de lado. El título son los trazos de");
    text.AppendLine("  Unbounded (SIL OFL 1.1): «Frog» en 700 y «Lock» en 400, en un lienzo de BrandWordmarkExtentWidth por");
    text.AppendLine("  BrandWordmarkExtentHeight. Sin colores ni tamaños de pantalla: esos son tokens (Tokens.axaml, Typography.axaml).");
    text.AppendLine("-->");
    text.AppendLine("<ResourceDictionary xmlns=\"https://github.com/avaloniaui\"");
    text.AppendLine("                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
    Geometry(text, "BrandFrogInk", frog.Ink());
    Geometry(text, "BrandFrogPaper", frog.Paper());
    Number(text, "BrandFrogExtent", 512);
    Geometry(text, "BrandWordmarkFrog", wordmark.Frog);
    Geometry(text, "BrandWordmarkLock", wordmark.Lock);
    Number(text, "BrandWordmarkExtentWidth", wordmark.Width);
    Number(text, "BrandWordmarkExtentHeight", wordmark.Height);
    text.AppendLine("</ResourceDictionary>");
    return text.ToString();
}

static void Geometry(StringBuilder text, string key, SKPath path) =>
    text.AppendLine(CultureInfo.InvariantCulture, $"  <StreamGeometry x:Key=\"{key}\">F1 {Round(path.ToSvgPathData())}</StreamGeometry>");

static void Number(StringBuilder text, string key, double value) =>
    text.AppendLine(CultureInfo.InvariantCulture, $"  <x:Double x:Key=\"{key}\">{value}</x:Double>");

static string Round(string data) => Regex.Replace(data, @"-?\d+(\.\d+)?(e-?\d+)?", match =>
    Math.Round(double.Parse(match.Value, CultureInfo.InvariantCulture), 2).ToString("0.##", CultureInfo.InvariantCulture));

static string Argument(string[] args, string name)
{
    var index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length || !File.Exists(args[index + 1]))
    {
        throw new ArgumentException($"falta {name} <archivo .ttf>");
    }

    return Path.GetFullPath(args[index + 1]);
}

static string FindRoot(string from)
{
    for (var directory = new DirectoryInfo(from); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "FrogLock.slnx")))
        {
            return directory.FullName;
        }
    }

    throw new InvalidOperationException("FrogLock.slnx not found above " + from);
}

internal sealed record Layer(SKPath Shape, bool Ink, float Stroke, bool Round);

internal sealed record Wordmark(SKPath Frog, SKPath Lock, double Width, double Height);

internal sealed record Simple(SKPath Body, SKPath Wisp, IReadOnlyList<SKPath> Face)
{
    public SKPath Ink()
    {
        using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 26, StrokeJoin = SKStrokeJoin.Round };
        using var outline = new SKPath();
        stroke.GetFillPath(Wisp, outline);
        return Body.Op(Wisp, SKPathOp.Union).Op(outline, SKPathOp.Union);
    }

    public SKPath Paper() => Face.Aggregate(new SKPath(Wisp), (union, part) => union.Op(part, SKPathOp.Union));
}
