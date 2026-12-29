using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuGet.Versioning;

namespace NuGetPe
{
    public static class ManifestUtility
    {
        private const string TokenStart = "TOKENSTART";
        private const string TokenEnd = "TOKENEND";
        private const string TokenMetadataStart = "0.0.0-" + TokenStart + ".";
        private const string TokenMetadataEnd = "." + TokenEnd;
        private static readonly Regex TokenRegex = new Regex(@"([$])(?:(?=(\\?))\2.)*?\1", RegexOptions.Compiled);
        private static readonly Regex MetadataRegEx = new Regex($@"0\.0\.0\-{TokenStart}\.([^.]+)\.{TokenEnd}", RegexOptions.Compiled);

        public static Stream ReadManifest(string file)
        {
            using var str = File.OpenRead(file);
            return ReadManifest(str);
        }


        public static bool IsTokenized(this NuGetVersion version)
        {
            ArgumentNullException.ThrowIfNull(version);
            var labels = version.ReleaseLabels.ToList();

            return labels.Count >= 3 && labels[0] == TokenStart && labels[labels.Count - 1] == TokenEnd;
        }

        /// <summary>
        /// Returns the version as it was authored, preserving forms such as <c>0.1</c> instead of
        /// expanding them to the normalized <c>0.1.0</c> that ToFullString()
        /// produces. Build metadata is preserved as well. Versions constructed programmatically
        /// have no original string, so those fall back to the full normalized string.
        /// </summary>
        public static string ToVerbatimString(this NuGetVersion version)
        {
            ArgumentNullException.ThrowIfNull(version);
            return string.IsNullOrEmpty(version.OriginalVersion) ? version.ToFullString() : version.OriginalVersion;
        }

        public static Stream ReadManifest(Stream stream)
        {
            // This method needs to replace tokens in version fields with a sentinel value
            // since the NuGetVersion object model doesn't support it.
            // Also needs to handle blank versions
            var xdoc = SecureXmlLoader.Load(stream);
            var ns = xdoc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            // Get the version node
            var version = xdoc.Root?.Descendants(ns + "version").FirstOrDefault();
            if (version is not null)
            {
                version.Value = ReplaceTokenWithMetadata(version.Value);
            }

            // Get dependency nodes
            var deps = xdoc.Root?.Descendants(ns + "dependency");
            if(deps is not null)
            {
                foreach (var dep in deps)
                {
                    var val = dep.GetOptionalAttributeValue("version");
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        dep.SetAttributeValue("version"!, ReplaceTokenWithMetadata(val));
                    }
                    else
                    {
                        // Some packages (like Paket.Core have version="" in the dependencies. NuGet doesn't handle it, so remove it so we can load.
                        dep.RemoveAttributes(static a => string.Equals("version", a.Name.LocalName, StringComparison.OrdinalIgnoreCase));
                    }
                }
            }            


            // The manifest utility exports licenseUrl for back compat, but it's not intended
            // for round-tripping
            // If license exists, strip licenseUrl


            if (xdoc.Root?.Descendants(ns + "license").Any() == true)
            {
                // Remove licenseUrl
                xdoc.Descendants(ns + "licenseUrl").Remove();
            }

            var ms = new MemoryStream();
            xdoc.Save(ms);
            ms.Position = 0;
            return ms;
        }

        /// <summary>
        /// Goes from $token$ to a marker value with 0.0.0+TOKENSTART.token.TOKENEND
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static string ReplaceTokenWithMetadata(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            // see if it's a token            

            var matches = TokenRegex.Matches(value);
#pragma warning disable CS8606 // Possible null reference assignment to iteration variable
#pragma warning disable CS8600 // Converting null literal or possible null value to non-nullable type.
            foreach (Match match in matches)
#pragma warning restore CS8600 // Converting null literal or possible null value to non-nullable type.
#pragma warning restore CS8606 // Possible null reference assignment to iteration variable
            {
                var token = match!.Value[1..^1];
                value = value.Replace(match.Value, $"{TokenMetadataStart}{token}{TokenMetadataEnd}", System.StringComparison.Ordinal);
            }

            return value;
        }

        /// <summary>
        /// Goes from marker 0.0.0+TOKENSTART.token.TOKENEND to the token $token$
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static string? ReplaceMetadataWithToken(string? value)
        {
            if (value == null)
            {
                return value;
            }

            // see if it's a token
            var matches = MetadataRegEx.Matches(value);

#pragma warning disable CS8606 // Possible null reference assignment to iteration variable
#pragma warning disable CS8600 // Converting null literal or possible null value to non-nullable type.
            foreach (Match match in matches)
#pragma warning restore CS8600 // Converting null literal or possible null value to non-nullable type.
#pragma warning restore CS8606 // Possible null reference assignment to iteration variable
            {
                var token = match!.Value[TokenMetadataStart.Length..^TokenMetadataEnd.Length];
                value = value.Replace(match.Value, $"${token}$", System.StringComparison.Ordinal);
            }

            return value;
        }

        public static void SaveToStream(Stream sourceStream, Stream destinationStream)
        {
            SaveToStream(sourceStream, destinationStream, null);
        }

        public static void SaveToStream(Stream sourceStream, Stream destinationStream, NuGetVersion? version)
        {
            // This method needs to replace tokens in version fields with a sentinel value
            // since the NuGetVersion object model doesn't support it.
            var xdoc = SecureXmlLoader.Load(sourceStream);
            var ns = xdoc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            // Get the version node. When a version is supplied, write it as authored instead of
            // the normalized form already present in the stream (for example 0.1 rather than 0.1.0).
            var versionElement = xdoc.Root?.Descendants(ns + "version").FirstOrDefault();
            if (versionElement is not null)
            {
                versionElement.Value = version is not null
                    ? ReplaceMetadataWithToken(version.ToVerbatimString())!
                    : ReplaceMetadataWithToken(versionElement.Value)!;
            }

            // Get dependency nodes
            var deps = xdoc.Root?.Descendants(ns + "dependency");
            if(deps is not null)
            {
                foreach (var dep in deps)
                {
                    var val = dep.GetOptionalAttributeValue("version");
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        dep.SetAttributeValue("version"!, ReplaceMetadataWithToken(val));
                    }
                }
            }            

            // The manifest utility exports licenseUrl for back compat, but it's not intended
            // for round-tripping
            // If license exists, strip licenseUrl


            if (xdoc.Root?.Descendants(ns + "license").Any() == true)
            {
                // Remove licenseUrl
                xdoc.Descendants(ns + "licenseUrl").Remove();
            }

            xdoc.Save(destinationStream);
        }

        /// <summary>
        /// Copies a manifest stream to another stream, replacing the version element with
        /// <paramref name="version"/>.
        /// </summary>
        public static void ReplaceVersion(Stream sourceStream, Stream destinationStream, string? version)
        {
            ArgumentNullException.ThrowIfNull(sourceStream);
            ArgumentNullException.ThrowIfNull(destinationStream);

            var xdoc = SecureXmlLoader.Load(sourceStream);
            var ns = xdoc.Root?.GetDefaultNamespace() ?? XNamespace.None;

            var versionElement = xdoc.Root?.Descendants(ns + "version").FirstOrDefault();
            if (versionElement is not null)
            {
                versionElement.Value = version ?? string.Empty;
            }

            xdoc.Save(destinationStream);
        }

        /// <summary>
        /// Copies a package archive to another stream, rewriting the manifest version to the
        /// form <paramref name="version"/> was authored in. NuGet.Packaging always writes the
        /// normalized full form (for example 0.1.0 for an authored 0.1), so packages saved
        /// through it need this pass to keep the authored form. When the authored and
        /// normalized forms are the same, the archive is copied unchanged.
        /// </summary>
        public static void RewritePackageVersion(Stream sourceStream, Stream destinationStream, NuGetVersion version)
        {
            ArgumentNullException.ThrowIfNull(sourceStream);
            ArgumentNullException.ThrowIfNull(destinationStream);
            ArgumentNullException.ThrowIfNull(version);

            var verbatim = version.ToVerbatimString();
            if (string.Equals(verbatim, version.ToFullString(), StringComparison.Ordinal))
            {
                sourceStream.CopyTo(destinationStream);
                return;
            }

            var desiredVersion = ReplaceMetadataWithToken(verbatim);
            using var sourceArchive = new ZipArchive(sourceStream, ZipArchiveMode.Read, leaveOpen: true);
            using var destinationArchive = new ZipArchive(destinationStream, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var entry in sourceArchive.Entries)
            {
                var destinationEntry = destinationArchive.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                destinationEntry.LastWriteTime = entry.LastWriteTime;
                using var entryStream = entry.Open();
                using var destinationEntryStream = destinationEntry.Open();
                if (IsManifestEntry(entry.FullName))
                {
                    ReplaceVersion(entryStream, destinationEntryStream, desiredVersion);
                }
                else
                {
                    entryStream.CopyTo(destinationEntryStream);
                }
            }
        }

        private static bool IsManifestEntry(string entryName)
        {
            return !entryName.Contains('/', StringComparison.Ordinal) && !entryName.Contains('\\', StringComparison.Ordinal)
                && entryName.EndsWith(Constants.ManifestExtension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
