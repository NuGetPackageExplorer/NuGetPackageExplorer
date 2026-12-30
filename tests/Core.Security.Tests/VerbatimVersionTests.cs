using System.IO.Compression;
using System.Net;
using System.Text;

using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Versioning;

using NuGetPackageExplorer.Types;

using NuGetPe;

using PackageExplorerViewModel;

namespace Core.Security.Tests;

public sealed class VerbatimVersionTests
{
    [Theory]
    [InlineData("0.1")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("0.1-beta")]
    [InlineData("1.0+meta")]
    [InlineData("1.2.3+meta")]
    public void ToVerbatimStringPreservesAuthoredForm(string authored)
    {
        var version = NuGetVersion.Parse(authored);

        Assert.Equal(authored, version.ToVerbatimString());
    }

    [Fact]
    public void ToVerbatimStringFallsBackToFullStringWhenConstructedProgrammatically()
    {
        Assert.Equal("1.0.0", new NuGetVersion(1, 0, 0).ToVerbatimString());
        Assert.Equal("0.1.0", new NuGetVersion(0, 1, 0).ToVerbatimString());
    }

    [Fact]
    public void PackageInfoVersionPreservesAuthoredForm()
    {
        var info = new PackageInfo(new PackageIdentity("Test.Package", NuGetVersion.Parse("0.1")));

        Assert.Equal("0.1", info.Version);
    }

    [Fact]
    public void EditableMetadataFileNamePreservesAuthoredForm()
    {
        var source = new ManifestMetadata
        {
            Id = "Test.Package",
            Version = NuGetVersion.Parse("0.1"),
            Description = "desc",
            Authors = new[] { "me" }
        };
        var metadata = new EditablePackageMetadata(source, new ThrowingUIServices(), null!);

        Assert.Equal("Test.Package.0.1", metadata.FileName);
        Assert.Equal("Test.Package 0.1", metadata.ToString());

        metadata.Version = NuGetVersion.Parse("0.2");
        Assert.Equal("Test.Package.0.2", metadata.FileName);
    }

    [Fact]
    public void EditableMetadataVersionSetterPreservesFormattingOnlyEdits()
    {
        var source = new ManifestMetadata
        {
            Id = "Test.Package",
            Version = NuGetVersion.Parse("0.1"),
            Description = "desc",
            Authors = new[] { "me" }
        };
        var metadata = new EditablePackageMetadata(source, new ThrowingUIServices(), null!);
        var changedProperties = new List<string?>();
        metadata.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        metadata.Version = NuGetVersion.Parse("0.1.0");

        Assert.Contains(nameof(EditablePackageMetadata.Version), changedProperties);
        Assert.Equal("0.1.0", metadata.Version.ToVerbatimString());
        Assert.Equal("Test.Package.0.1.0", metadata.FileName);
        Assert.Equal("Test.Package 0.1.0", metadata.ToString());

        using var rawManifestStream = new MemoryStream();
        Manifest.Create(metadata).Save(rawManifestStream);
        rawManifestStream.Position = 0;
        using var exportedManifestStream = new MemoryStream();
        ManifestUtility.SaveToStream(rawManifestStream, exportedManifestStream, metadata.Version);

        var exportedManifest = Encoding.UTF8.GetString(exportedManifestStream.ToArray());
        Assert.Contains("<version>0.1.0</version>", exportedManifest, StringComparison.Ordinal);
        Assert.DoesNotContain("<version>0.1</version>", exportedManifest, StringComparison.Ordinal);

        var countBeforeNoOp = changedProperties.Count;
        metadata.Version = NuGetVersion.Parse("0.1.0");
        Assert.Equal(countBeforeNoOp, changedProperties.Count);
    }

    [Fact]
    public void SaveToStreamWritesAuthoredVersionWhenSupplied()
    {
        using var sourceStream = new MemoryStream(Encoding.UTF8.GetBytes(CreateManifest("0.1.0")));
        using var destinationStream = new MemoryStream();

        ManifestUtility.SaveToStream(sourceStream, destinationStream, NuGetVersion.Parse("0.1"));

        var output = Encoding.UTF8.GetString(destinationStream.ToArray());
        Assert.Contains("<version>0.1</version>", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<version>0.1.0</version>", output, StringComparison.Ordinal);
    }

    [Fact]
    public void RewritePackageVersionPreservesAuthoredVersionInManifest()
    {
        var package = CreatePackage("0.1.0");
        using var sourceStream = new MemoryStream(package);
        using var destinationStream = new MemoryStream();

        ManifestUtility.RewritePackageVersion(sourceStream, destinationStream, NuGetVersion.Parse("0.1"));

        var rewritten = destinationStream.ToArray();
        Assert.Contains("<version>0.1</version>", ReadManifest(rewritten), StringComparison.Ordinal);
        Assert.Equal(new byte[] { 1, 2, 3 }, ReadEntry(rewritten, "lib/_._"));
    }

    [Fact]
    public void RewritePackageVersionPreservesBuildMetadata()
    {
        var package = CreatePackage("1.0.0+meta");
        using var sourceStream = new MemoryStream(package);
        using var destinationStream = new MemoryStream();

        ManifestUtility.RewritePackageVersion(sourceStream, destinationStream, NuGetVersion.Parse("1.0+meta"));

        Assert.Contains("<version>1.0+meta</version>", ReadManifest(destinationStream.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public void RewritePackageVersionCopiesPackageUnchangedWhenFormsMatch()
    {
        var package = CreatePackage("1.0.0");
        using var sourceStream = new MemoryStream(package);
        using var destinationStream = new MemoryStream();

        ManifestUtility.RewritePackageVersion(sourceStream, destinationStream, NuGetVersion.Parse("1.0.0"));

        Assert.Equal(package, destinationStream.ToArray());
    }

    [Fact]
    public void SavePackagePreservesAuthoredVersionAndPayload()
    {
        var metadata = new ManifestMetadata
        {
            Id = "Test.Package",
            Version = NuGetVersion.Parse("0.1"),
            Description = "desc",
            Authors = new[] { "me" }
        };
        var payload = new byte[] { 1, 2, 3 };
        var files = new IPackageFile[] { new InMemoryPackageFile("lib/_._", payload) };
        var targetPath = Path.Combine(Path.GetTempPath(), $"npe-verbatim-{Guid.NewGuid():N}.nupkg");

        try
        {
            PackageHelper.SavePackage(metadata, files, targetPath, useTempFile: true);

            var savedPackage = File.ReadAllBytes(targetPath);
            var savedManifest = ReadManifest(savedPackage);
            Assert.Contains("<version>0.1</version>", savedManifest, StringComparison.Ordinal);
            Assert.DoesNotContain("<version>0.1.0</version>", savedManifest, StringComparison.Ordinal);
            Assert.Equal(payload, ReadEntry(savedPackage, "lib/_._"));
        }
        finally
        {
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }
        }
    }

    private sealed class InMemoryPackageFile : PackageFileBase
    {
        private readonly byte[] _content;

        public InMemoryPackageFile(string path, byte[] content) : base(path)
        {
            _content = content;
        }

        public override DateTimeOffset LastWriteTime { get; } = DateTimeOffset.UtcNow;

        public override Stream GetStream() => new MemoryStream(_content, writable: false);
    }

    private static string CreateManifest(string version)
    {
        return $"""
            <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
              <metadata>
                <id>Test.Package</id>
                <version>{version}</version>
                <authors>me</authors>
                <description>desc</description>
              </metadata>
            </package>
            """;
    }

    private static byte[] CreatePackage(string version)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = archive.CreateEntry("Test.Package.nuspec");
            using (var writer = new StreamWriter(manifestEntry.Open()))
            {
                writer.Write(CreateManifest(version));
            }

            var fileEntry = archive.CreateEntry("lib/_._");
            using (var fileStream = fileEntry.Open())
            {
                fileStream.Write(new byte[] { 1, 2, 3 });
            }
        }

        return stream.ToArray();
    }

    private static string ReadManifest(byte[] package)
    {
        using var stream = new MemoryStream(package);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static byte[] ReadEntry(byte[] package, string name)
    {
        using var stream = new MemoryStream(package);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry(name);
        Assert.NotNull(entry);
        using var entryStream = entry.Open();
        using var copy = new MemoryStream();
        entryStream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed class ThrowingUIServices : IUIServices
    {
        public object Initialize() => throw new NotImplementedException();

        public bool OpenSaveFileDialog(string title, string defaultFileName, string? initialDirectory, string filter, bool overwritePrompt, out string selectedFilePath, out int selectedFilterIndex) => throw new NotImplementedException();

        public bool OpenFileDialog(string title, string filter, out string selectedFileName) => throw new NotImplementedException();

        public bool OpenMultipleFilesDialog(string title, string filter, out string[] selectedFileNames) => throw new NotImplementedException();

        public bool OpenRenameDialog(string currentName, string description, out string newName) => throw new NotImplementedException();

        public bool OpenCredentialsDialog(string target, out NetworkCredential? networkCredential) => throw new NotImplementedException();

        public bool OpenPublishDialog(object viewModel) => throw new NotImplementedException();

        public bool OpenSignatureValidationDialog(object viewModel) => throw new NotImplementedException();

        public bool OpenSignPackageDialog(object viewModel, out string signedPackagePath) => throw new NotImplementedException();

        public bool OpenFolderDialog(string title, string initialPath, out string selectedPath) => throw new NotImplementedException();

        public bool Confirm(string title, string message) => throw new NotImplementedException();

        public bool Confirm(string title, string message, bool isWarning) => throw new NotImplementedException();

        public bool? ConfirmWithCancel(string title, string message) => throw new NotImplementedException();

        public void Show(string message, MessageLevel messageLevel) => throw new NotImplementedException();

        public Tuple<bool?, bool> ConfirmMoveFile(string fileName, string targetFolder, int numberOfItemsLeft) => throw new NotImplementedException();

        public bool TrySelectPortableFramework(out string portableFramework) => throw new NotImplementedException();

        public bool ConfirmCloseEditor(string title, string message) => throw new NotImplementedException();

        public Task BeginInvoke(Action action) => throw new NotImplementedException();
    }
}
