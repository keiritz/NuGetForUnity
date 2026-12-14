using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace NuGetForUnity.Cli.Tests
{
    public class UnityBuiltInPackageOverridesTests
    {
        private const string WindowsOverrides = "BCLExtensions/TargetingPacks/netstandard2.1/data/PackageOverrides.txt";
        private const string MacOverrides = "Resources/Scripting/" + WindowsOverrides;

        private string projectDirectory = null!;
        private string contentsDirectory = null!;

        [SetUp]
        public void SetUp()
        {
            projectDirectory = Directory.CreateTempSubdirectory("nuget-for-unity-").FullName;
            contentsDirectory = Directory.CreateDirectory(Path.Combine(projectDirectory, "Editor Contents")).FullName;
            var assets = Directory.CreateDirectory(Path.Combine(projectDirectory, "Assets")).FullName;
            var settings = Directory.CreateDirectory(Path.Combine(projectDirectory, "ProjectSettings")).FullName;
            File.WriteAllText(Path.Combine(settings, "ProjectVersion.txt"), "m_EditorVersion: 6000.5.5f1\n");
            File.WriteAllText(Path.Combine(settings, "ProjectSettings.asset"), "apiCompatibilityLevel: 6\n");
            File.WriteAllText(Path.Combine(assets, "packages.config"), "<packages />");
            File.WriteAllText(
                Path.Combine(assets, "NuGet.config"),
                "<configuration><packageSources><add key=\"Local\" value=\"Packages\" /></packageSources>" +
                "<config><add key=\"verbose\" value=\"true\" /></config></configuration>");
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(projectDirectory, true);
        }

        [TestCase(WindowsOverrides)]
        [TestCase(MacOverrides)]
        public async Task RestoreFindsOverridesInEitherContentsLayout(string relativePath)
        {
            var path = WriteOverrides(relativePath, "System.Text.Json|8.0.6");

            var (exitCode, output, errors) = await Restore();

            Assert.That(exitCode, Is.Zero, errors);
            Assert.That(output, Does.Contain($"from '{path}'): System.Text.Json 8.0.6"));
        }

        [Test]
        public async Task RestorePrefersTheDirectContentsLayout()
        {
            var path = WriteOverrides(WindowsOverrides, "System.Text.Json|8.0.6");
            WriteOverrides(MacOverrides, "System.Text.Json|9.0.0");

            var (exitCode, output, errors) = await Restore();

            Assert.That(exitCode, Is.Zero, errors);
            Assert.That(output, Does.Contain($"from '{path}'): System.Text.Json 8.0.6"));
        }

        [Test]
        public async Task RestoreReportsBothPathsWhenNeitherExists()
        {
            var (exitCode, _, errors) = await Restore();

            Assert.That(exitCode, Is.EqualTo(1), errors);
            Assert.That(errors, Does.Contain($"'{GetOverridesPath(WindowsOverrides)}', '{GetOverridesPath(MacOverrides)}'"));
        }

        [TestCase(WindowsOverrides, "")]
        [TestCase(WindowsOverrides, "invalid")]
        [TestCase(MacOverrides, "")]
        [TestCase(MacOverrides, "invalid")]
        public async Task RestoreRejectsOverridesWithoutValidEntries(string relativePath, string content)
        {
            if (relativePath == WindowsOverrides)
            {
                WriteOverrides(MacOverrides, "System.Text.Json|8.0.6");
            }

            var path = WriteOverrides(relativePath, content);

            var (exitCode, _, errors) = await Restore();

            Assert.That(exitCode, Is.EqualTo(1), errors);
            Assert.That(errors, Does.Contain($"The file '{path}' doesn't contain any entry"));
        }

        [Test]
        public async Task RestoreDoesNotFallBackWhenTheDirectPathCannotBeRead()
        {
            var path = Directory.CreateDirectory(GetOverridesPath(WindowsOverrides)).FullName;
            WriteOverrides(MacOverrides, "System.Text.Json|8.0.6");

            var (exitCode, _, errors) = await Restore();

            Assert.That(exitCode, Is.EqualTo(1), errors);
            Assert.That(errors, Does.Contain($"Failed to read the file '{path}'"));
        }

        [TestCase(WindowsOverrides)]
        [TestCase(MacOverrides)]
        public async Task RestoreStillRejectsIncompatiblePackages(string relativePath)
        {
            var overridesPath = WriteOverrides(relativePath, "System.Text.Json|8.0.6");
            File.WriteAllText(
                Path.Combine(projectDirectory, "Assets", "packages.config"),
                "<packages><package id=\"System.Text.Json\" version=\"10.0.9\" /></packages>");

            var (exitCode, _, errors) = await Restore();

            Assert.That(exitCode, Is.EqualTo(1), errors);
            Assert.That(errors, Does.Contain("refuses to install 'System.Text.Json' 10.0.9"));
            Assert.That(errors, Does.Contain(overridesPath));
            Assert.That(Directory.Exists(Path.Combine(projectDirectory, "Assets", "Packages", "System.Text.Json.10.0.9")), Is.False);
        }

        private string GetOverridesPath(string relativePath)
        {
            return Path.GetFullPath(Path.Combine(contentsDirectory, relativePath));
        }

        private string WriteOverrides(string relativePath, string content)
        {
            var path = GetOverridesPath(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        private async Task<(int ExitCode, string Output, string Errors)> Restore()
        {
            var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add(typeof(Program).Assembly.Location);
            startInfo.ArgumentList.Add("restore");
            startInfo.ArgumentList.Add(projectDirectory);
            startInfo.Environment["NUGETFORUNITY_UNITY_CONTENTS_PATH"] = contentsDirectory;

            using var process = Process.Start(startInfo)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, await output, await errors);
        }
    }
}
