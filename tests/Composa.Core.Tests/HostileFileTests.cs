using System.IO.Compression;
using System.Text;
using Composa.Editing;
using Composa.IO;
using Composa.IO.Psd;
using Composa.IO.Xcf;
using Composa.Model;
using SkiaSharp;

namespace Composa.Core.Tests;

/// <summary>Files made to harm the reader rather than to be read: each is refused, and none is taken for something it is not.</summary>
public class HostileFileTests
{
    /// <summary>A project whose image entries and layer records are written by hand, as nothing in the app would write them.</summary>
    private static MemoryStream Project(string layers, params (string Name, byte[] Bytes)[] images)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in images)
            {
                using var image = zip.CreateEntry("images/" + name).Open();
                image.Write(bytes);
            }
            using var manifest = zip.CreateEntry("manifest.json").Open();
            manifest.Write(Encoding.UTF8.GetBytes($$"""{"format":"{{ProjectFile.Format}}","version":1,"width":8,"height":8,"resolution":72,"layers":[{{layers}}]}"""));
        }
        stream.Position = 0;
        return stream;
    }

    private static string Raster(string image, string? mask = null) =>
        $$"""{"id":"{{Guid.NewGuid()}}","name":"L","kind":"raster","visible":true,"opacity":1,"blend":"normal","imageFile":"{{image}}"{{(mask == null ? "" : $",\"maskFile\":\"{mask}\"")}}}""";

    private static byte[] GrayPng(int width, int height)
    {
        using var gray = new SKBitmap(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque));
        gray.Erase(SKColors.White);
        using var data = gray.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// The renderer takes a layer's pixels for four bytes each and a mask's for one, so a bitmap of one kind in the
    /// other's place is read past its end.
    /// </summary>
    [Fact]
    public void One_image_named_as_both_pixels_and_mask_is_decoded_as_each()
    {
        // The first layer brings the entry in as a mask, the second asks for it as pixels, and the first asks both ways at once.
        using var stream = Project(Raster("a.png", "a.png") + "," + Raster("b.png", "c.png") + "," + Raster("c.png"),
            ("a.png", GrayPng(8, 8)), ("b.png", GrayPng(8, 8)), ("c.png", GrayPng(8, 8)));
        foreach (var layer in ProjectFile.Read(stream).AllLayers())
        {
            Assert.Equal(SKColorType.Rgba8888, layer.Pixels!.ColorType);
            if (layer.Mask is { } mask) Assert.Equal(SKColorType.Alpha8, mask.ColorType);
        }
    }

    [Fact]
    public void A_mask_larger_than_any_surface_is_refused_before_it_is_decoded()
    {
        using var stream = Project(Raster("a.png", "m.png"), ("a.png", GrayPng(8, 8)), ("m.png", GrayPng(DocumentLimits.MaxSide + 1, 1)));
        Assert.Contains("larger", Assert.Throws<InvalidDataException>(() => ProjectFile.Read(stream)).Message);
    }

    /// <summary>Nesting costs a file eight bytes a level and the reader a stack frame, and running out of stack ends the program with every unsaved document in it.</summary>
    [Fact]
    public void A_photoshop_descriptor_nested_without_end_is_unreadable_rather_than_fatal()
    {
        var bytes = new PsdWriter.Buffer();
        bytes.U32(0); bytes.Key("null"); bytes.U32(1); bytes.Key("Nest");
        for (var level = 0; level < 200_000; level++) { bytes.Ascii("VlLs"); bytes.U32(1); }
        Assert.Null(PsdDescriptor.TryRead(bytes.ToArray()));
    }

    [Fact]
    public void A_project_whose_images_need_more_than_there_is_memory_for_is_refused()
    {
        using var stream = Project(Raster("a.png") + "," + Raster("b.png"), ("a.png", GrayPng(8, 8)), ("b.png", GrayPng(8, 8)));
        Assert.Equal(2, ProjectFile.Read(stream, rasterBytes: 2 * 8 * 8 * 4).Layers.Count);
        stream.Position = 0;
        Assert.Throws<InvalidDataException>(() => ProjectFile.Read(stream, rasterBytes: 2 * 8 * 8 * 4 - 1));
    }

    [Fact]
    public void A_gzipped_file_that_unpacks_past_the_limit_is_refused()
    {
        var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(new byte[1000]);
        Assert.Equal(1000, XcfReader.Unpack(packed.ToArray(), 1000).Length);
        Assert.Throws<XcfException>(() => XcfReader.Unpack(packed.ToArray(), 999));
    }

    [Fact]
    public void A_program_is_only_found_in_an_absolute_folder_of_the_path()
    {
        var folder = Directory.CreateTempSubdirectory("kamala-studio-tests-").FullName;
        try
        {
            var program = Path.Combine(folder, OperatingSystem.IsWindows() ? "tool.exe" : "tool");
            File.WriteAllBytes(program, [0]);
            Assert.Equal(program, ProgramPath.Find("tool", folder));
            Assert.Null(ProgramPath.Find("tool", Path.GetRelativePath(Environment.CurrentDirectory, folder) is var relative && !Path.IsPathFullyQualified(relative) ? relative : "."));
            Assert.Null(ProgramPath.Find("tool", ""));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Theory]
    [InlineData("II*\0", "tiff")]
    [InlineData("MM\0*", "tiff")]
    [InlineData("\0\0\0\u001cftypheic", "heic")]
    [InlineData("\0\0\0\u001cftypavif", "avif")]
    [InlineData("\0\0\0\u001cftypisom", null)] // A film.
    [InlineData("<svg><image/>", null)]
    [InlineData("push graphic-context", null)]
    public void Only_the_formats_meant_for_imagemagick_reach_it(string start, string? format)
    {
        var path = Path.Combine(Path.GetTempPath(), "kamala-studio-" + Guid.NewGuid().ToString("N") + ".tiff");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(start.PadRight(16, '\0')));
        try { Assert.Equal(format, ImageMagick.FormatOf(path)); }
        finally { TempFiles.Delete(path); }
    }
}
