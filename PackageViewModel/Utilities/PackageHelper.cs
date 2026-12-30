using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using NuGet.Packaging;
using NuGetPackageExplorer.Types;
using NuGetPe;

namespace PackageExplorerViewModel
{
    internal static class PackageHelper
    {
        public static void SavePackage(IPackageMetadata packageMetadata, IEnumerable<IPackageFile> files,
                                       string targetFilePath, bool useTempFile)
        {
            var builder = new PackageBuilder();
            // set metadata
            CopyMetadata(packageMetadata, builder);

            // add files
            builder.Files.AddRange(files);

            // create package in the temporary file first in case the operation fails which would
            // override existing file with a 0-byte file.
            var fileNameToUse = useTempFile ? Path.GetTempFileName() : targetFilePath;
            try
            {
                using (Stream stream = File.Create(fileNameToUse))
                {
                    builder.Save(stream);
                }

                // PackageBuilder writes the normalized version (0.1.0 for an authored 0.1).
                // Restore the authored form in the manifest inside the package when it differs.
                RewritePackageVersion(fileNameToUse, packageMetadata);

                if (useTempFile)
                {
                    File.Copy(fileNameToUse, targetFilePath, true);
                }
            }
            finally
            {
                try
                {
                    if (useTempFile && File.Exists(fileNameToUse))
                    {
                        File.Delete(fileNameToUse);
                    }
                }
                catch
                {
                    // don't care if this fails
                }
            }
        }

        private static void RewritePackageVersion(string packagePath, IPackageMetadata packageMetadata)
        {
            var version = packageMetadata.Version;
            if (version == null || string.Equals(version.ToVerbatimString(), version.ToFullString(), StringComparison.Ordinal))
            {
                return;
            }

            var rewrittenPath = Path.GetTempFileName();
            try
            {
                using (var packageStream = File.OpenRead(packagePath))
                using (var rewrittenStream = File.Create(rewrittenPath))
                {
                    ManifestUtility.RewritePackageVersion(packageStream, rewrittenStream, version);
                }

                File.Copy(rewrittenPath, packagePath, true);
            }
            finally
            {
                try
                {
                    if (File.Exists(rewrittenPath))
                    {
                        File.Delete(rewrittenPath);
                    }
                }
                catch
                {
                    // don't care if this fails
                }
            }
        }

        private static void CopyMetadata(IPackageMetadata source, PackageBuilder builder)
        {
            builder.Populate(new ManifestMetadata(source));
        }

        public static IPackage BuildPackage(IPackageMetadata metadata, IEnumerable<IPackageFile> files)
        {
            var builder = new PackageBuilder();
            CopyMetadata(metadata, builder);
            builder.Files.AddRange(files);
            return builder.Build();
        }

        public static IEnumerable<PackageIssue> Validate
            (this IPackage package, IEnumerable<IPackageRule> rules, string packageSource)
        {
            foreach (var rule in rules)
            {
                if (rule != null)
                {
                    PackageIssue[]? issues = null;
                    try
                    {
                        issues = rule.Validate(package, packageSource).ToArray();
                    }
                    catch (Exception)
                    {
                        issues = Array.Empty<PackageIssue>();
                    }

                    // can't yield inside a try/catch block
                    foreach (var issue in issues)
                    {
                        yield return issue;
                    }
                }
            }
        }
    }
}
