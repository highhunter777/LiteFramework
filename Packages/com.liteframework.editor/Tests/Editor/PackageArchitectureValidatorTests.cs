// Responsibility: Verifies package architecture boundaries and validator failures.
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using LiteFramework.Editor.Validation;

namespace LiteFramework.Editor.Tests
{
    public sealed class PackageArchitectureValidatorTests
    {
        private string _temporaryRoot;

        [SetUp]
        public void SetUp()
        {
            _temporaryRoot = Path.Combine(Path.GetTempPath(), "LiteFrameworkValidation_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_temporaryRoot, "Packages"));
            Directory.CreateDirectory(Path.Combine(_temporaryRoot, "Assets"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_temporaryRoot))
            {
                Directory.Delete(_temporaryRoot, true);
            }
        }

        [Test]
        public void ValidTopologyPasses()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new string[0]);
            WritePackage("com.liteframework.contracts", "LiteFramework.Contracts", true, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.runtime", "LiteFramework.Runtime", true, new[] { "LiteFramework.Core", "LiteFramework.Contracts" });
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core", "LiteFramework.Contracts", "LiteFramework.Runtime", "UnityEngine.CoreModule" });
            WritePackage("com.liteframework.platform.sample", "LiteFramework.Sample", false, new[] { "LiteFramework.Unity" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.True, report.BuildSummary("valid"));
        }

        [Test]
        public void ContractsAndRuntimeMustUseExactL0References()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new string[0]);
            WritePackage("com.liteframework.contracts", "LiteFramework.Contracts", true, new[] { "LiteFramework.Core", "LiteFramework.Optional" });
            WritePackage("com.liteframework.runtime", "LiteFramework.Runtime", false, new[] { "LiteFramework.Core", "LiteFramework.Contracts" });
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core", "LiteFramework.Contracts", "LiteFramework.Runtime" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("L0"), Does.Contain("引用超出允许范围"));
            Assert.That(report.BuildSummary("L0"), Does.Contain("noEngineReferences"));
        }

        [Test]
        public void L0CannotReferenceOptionalPackages()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new string[0]);
            WritePackage("com.liteframework.contracts", "LiteFramework.Contracts", true, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.runtime", "LiteFramework.Runtime", true, new[] { "LiteFramework.Core", "LiteFramework.Contracts", "LiteFramework.Gameplay" });
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core", "LiteFramework.Contracts", "LiteFramework.Runtime" });
            WritePackage("com.liteframework.gameplay.test", "LiteFramework.Gameplay", false, new string[0]);

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("L0"), Does.Contain("runtime 的引用超出允许范围：LiteFramework.Gameplay"));
        }

        [Test]
        public void CoreUnityAndThirdPartyReferencesAreRejected()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new[] { "UnityEngine.CoreModule", "UniTask" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("core"), Does.Contain("references 必须为空"));
        }

        [Test]
        public void CoreWithoutNoEngineReferencesIsRejected()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", false, new string[0]);

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("core"), Does.Contain("noEngineReferences"));
        }

        [Test]
        public void UnityReversePluginReferenceIsRejected()
        {
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Adapter" });
            WritePackage("com.liteframework.platform.sample", "LiteFramework.Adapter", false, new string[0]);

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("unity"), Does.Contain("com.liteframework.unity 的引用超出允许范围"));
        }

        [Test]
        public void GuidReferencesAreCheckedAgainstActualPackageOwnership()
        {
            const string guid = "a61955f04eba4c0b827540eb31339500";
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "GUID:" + guid });
            WritePackage("com.liteframework.asset.sample", "UnityEngine.SampleModule", true, Array.Empty<string>());
            string assembly = Path.Combine(_temporaryRoot, "Packages", "com.liteframework.asset.sample", "Runtime", "UnityEngine.SampleModule.asmdef");
            File.WriteAllText(assembly + ".meta", "fileFormatVersion: 2\nguid: " + guid + "\n");
            Assert.That(Validate().BuildSummary("guid"), Does.Contain("引用超出允许范围：UnityEngine.SampleModule"));
        }

        [Test]
        public void L0PackageManifestCannotDependOnAnOptionalPackage()
        {
            const string package = "com.liteframework.core";
            WritePackage(package, "LiteFramework.Core", true, Array.Empty<string>());
            string manifest = Path.Combine(_temporaryRoot, "Packages", package, "package.json");
            File.WriteAllText(manifest, PackageJson(package).TrimEnd('}') + ",\"dependencies\":{\"com.liteframework.asset.sample\":\"0.1.0\"}}");
            Assert.That(Validate().BuildSummary("manifest"), Does.Contain("L0 包清单依赖超出允许范围"));
        }

        [Test]
        public void NetworkContractsMustBeEngineIndependent()
        {
            WritePackage("com.liteframework.network.contracts", "LiteFramework.Network.Contracts", false, Array.Empty<string>());
            Assert.That(Validate().BuildSummary("network"), Does.Contain("network.contracts 必须设置 noEngineReferences"));
        }

        [Test]
        public void RuntimeFrameworkAssemblyUnderAssetsIsRejected()
        {
            string directory = Path.Combine(_temporaryRoot, "Assets", "Editor");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "Forbidden.asmdef"), "{\"name\":\"LiteFramework.Forbidden\"}");
            File.WriteAllText(Path.Combine(directory, "Allowed.asmdef"), "{\"name\":\"LiteFramework.EditorOnly\",\"includePlatforms\":[\"Editor\"]}");
            var summary = Validate().BuildSummary("assets");
            Assert.That(summary, Does.Contain("Forbidden.asmdef"));
            Assert.That(summary, Does.Not.Contain("Allowed.asmdef"));
        }

        [Test]
        public void MvpAndMvvmMutualDependencyIsRejected()
        {
            WritePackage("com.liteframework.ui.mvp", "LiteFramework.UI.Mvp", false, new[] { "LiteFramework.UI.Mvvm" });
            WritePackage("com.liteframework.ui.mvvm", "LiteFramework.UI.Mvvm", false, new[] { "LiteFramework.UI.Mvp" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("ui"), Does.Contain("ui.mvp 与 ui.mvvm"));
        }

        [Test]
        public void RuntimeCycleIsRejected()
        {
            WritePackage("com.liteframework.a", "LiteFramework.A", false, new[] { "LiteFramework.B" });
            WritePackage("com.liteframework.b", "LiteFramework.B", false, new[] { "LiteFramework.A" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("cycle"), Does.Contain("循环引用"));
        }

        [Test]
        public void PackageNameMismatchIsRejected()
        {
            string directory = Path.Combine(_temporaryRoot, "Packages", "com.liteframework.bad");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "package.json"), PackageJson("com.liteframework.other"));

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("package"), Does.Contain("包目录名与 package.json name 不一致"));
        }

        [Test]
        public void CurrentProjectScanPasses()
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            ValidationReport report = PackageArchitectureValidator.Validate(
                Path.Combine(projectRoot, "Packages"), Path.Combine(projectRoot, "Assets"));

            Assert.That(report.Success, Is.True, report.BuildSummary("current project"));
        }

        private ValidationReport Validate()
        {
            return PackageArchitectureValidator.Validate(
                Path.Combine(_temporaryRoot, "Packages"), Path.Combine(_temporaryRoot, "Assets"));
        }

        private void WritePackage(string packageName, string assemblyName, bool noEngineReferences, string[] references)
        {
            string directory = Path.Combine(_temporaryRoot, "Packages", packageName);
            Directory.CreateDirectory(Path.Combine(directory, "Runtime"));
            File.WriteAllText(Path.Combine(directory, "package.json"), PackageJson(packageName));
            string referenceJson = string.Empty;
            for (int i = 0; i < references.Length; i++)
            {
                if (i > 0) referenceJson += ", ";
                referenceJson += "\"" + references[i] + "\"";
            }
            File.WriteAllText(Path.Combine(directory, "Runtime", assemblyName + ".asmdef"),
                "{\n  \"name\": \"" + assemblyName + "\",\n  \"noEngineReferences\": " +
                (noEngineReferences ? "true" : "false") + ",\n  \"references\": [" + referenceJson + "]\n}");
        }

        private static string PackageJson(string name)
        {
            return "{\n  \"name\": \"" + name + "\",\n  \"version\": \"0.1.0\",\n  \"displayName\": \"Test Package\"\n}";
        }
    }
}
