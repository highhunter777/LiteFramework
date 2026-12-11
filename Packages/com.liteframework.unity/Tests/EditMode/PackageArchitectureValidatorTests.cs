using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using LiteFramework.Editor.Validation;

namespace LiteFramework.Editor.Tests
{
    /// <summary>
    /// 验证包与程序集边界规则的诊断结果。
    /// </summary>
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
            if (Directory.Exists(_temporaryRoot)) Directory.Delete(_temporaryRoot, true);
        }

        [Test]
        public void ValidTopologyPasses()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core", "UnityEngine.CoreModule" });
            WritePackage("com.liteframework.platform.sample", "LiteFramework.Sample", false, new[] { "LiteFramework.Unity" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.True, report.BuildSummary("valid"));
        }

        [Test]
        public void CoreAndUnityMustUseExactLayerReferences()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new[] { "LiteFramework.Optional" });
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core", "LiteFramework.Optional" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("L0"), Does.Contain("references 必须为空"));
            Assert.That(report.BuildSummary("L0"), Does.Contain("引用超出允许范围"));
        }

        [Test]
        public void CoreAndUnityCannotReferenceOptionalPackages()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new[] { "LiteFramework.Gameplay" });
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.gameplay.test", "LiteFramework.Gameplay", false, Array.Empty<string>());

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("L0"), Does.Contain("Core 运行时 asmdef 的 references 必须为空"));
        }

        [Test]
        public void CoreReferencesAndEngineFlagsAreRejected()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, new[] { "UnityEngine.CoreModule", "UniTask" });

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("core"), Does.Contain("references 必须为空"));
        }

        [Test]
        public void CoreWithoutNoEngineReferencesIsRejected()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", false, Array.Empty<string>());

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("core"), Does.Contain("noEngineReferences"));
        }

        [Test]
        public void UnityReversePluginReferenceIsRejected()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Adapter" });
            WritePackage("com.liteframework.platform.sample", "LiteFramework.Adapter", false, Array.Empty<string>());

            ValidationReport report = Validate();

            Assert.That(report.Success, Is.False);
            Assert.That(report.BuildSummary("unity"), Does.Contain("com.liteframework.unity 的引用超出允许范围"));
        }

        [Test]
        public void GuidReferencesAreCheckedAgainstActualPackageOwnership()
        {
            const string guid = "a61955f04eba4c0b827540eb31339500";
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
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
        public void InfrastructurePluginsMayReferenceOnlyTheirOwnVendorsAndL0()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.asset.yooasset", "LiteFramework.Asset.YooAsset", false,
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "YooAsset" }, "com.tuyoogame.yooasset");
            WritePackage("com.liteframework.hotupdate.hybridclr", "LiteFramework.HotUpdate.HybridClr", false,
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "HybridCLR.Runtime" }, "com.code-philosophy.hybridclr");

            var report = Validate();
            Assert.That(report.Success, Is.True, report.BuildSummary("L1"));
        }

        [TestCase("com.liteframework.asset.yooasset", "LiteFramework.Asset.YooAsset",
            "com.liteframework.hotupdate.hybridclr", "LiteFramework.HotUpdate.HybridClr", "HybridCLR.Runtime")]
        [TestCase("com.liteframework.hotupdate.hybridclr", "LiteFramework.HotUpdate.HybridClr",
            "com.liteframework.asset.yooasset", "LiteFramework.Asset.YooAsset", "YooAsset")]
        public void InfrastructurePluginsRejectPeerAndForeignVendorReferences(string sourcePackage, string sourceAssembly,
            string peerPackage, string peerAssembly, string foreignVendor)
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            WritePackage(sourcePackage, sourceAssembly, false, new[] { peerAssembly, foreignVendor }, peerPackage);
            WritePackage(peerPackage, peerAssembly, false, Array.Empty<string>());

            string summary = Validate().BuildSummary("L1");
            Assert.That(summary, Does.Contain("L1 包清单依赖超出允许范围：" + peerPackage));
            Assert.That(summary, Does.Contain("L1 程序集引用超出允许范围：" + peerAssembly));
            Assert.That(summary, Does.Contain("L1 程序集引用超出允许范围：" + foreignVendor));
        }

        [Test]
        public void NetworkContractsMustBeEngineIndependent()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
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
        public void AudioBackendAllowsUiOnlyThroughConditionalBridge()
        {
            const string package = "com.liteframework.audio.unity";
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.audio.core", "LiteFramework.Audio.Core", true,
                new[] { "LiteFramework.Core" }, "com.liteframework.core");
            WritePackage(package, "LiteFramework.Audio.Unity", false,
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "LiteFramework.Audio.Core", "UnityEngine.AudioModule" });

            string directory = Path.Combine(_temporaryRoot, "Packages", package, "Runtime");
            string bridge = Path.Combine(directory, "LiteFramework.Audio.UiBridge.asmdef");
            const string bridgeDefinition = "{\"name\":\"LiteFramework.Audio.UiBridge\",\"noEngineReferences\":true," +
                "\"references\":[\"LiteFramework.Core\",\"LiteFramework.Audio.Core\",\"LiteFramework.UI.Core\"]";
            File.WriteAllText(bridge, bridgeDefinition + ",\"defineConstraints\":[\"LITEFRAMEWORK_UI_CORE\"]," +
                "\"versionDefines\":[{\"name\":\"com.liteframework.ui.core\",\"expression\":\"\"," +
                "\"define\":\"LITEFRAMEWORK_UI_CORE\"}]}");
            ValidationReport valid = Validate();
            Assert.That(valid.Success, Is.True, valid.BuildSummary("音频包边界"));

            WritePackage(package, "LiteFramework.Audio.Unity", false, new[] { "LiteFramework.UI.Core", "UnityEngine.UI" });
            File.WriteAllText(bridge, bridgeDefinition.Replace(":true", ":false") + "}");
            string invalid = Validate().BuildSummary("音频包边界");
            Assert.That(invalid, Does.Contain("引用超出允许范围：LiteFramework.UI.Core"));
            Assert.That(invalid, Does.Contain("引用超出允许范围：UnityEngine.UI"));
            Assert.That(invalid, Does.Contain("noEngineReferences"));
            Assert.That(invalid, Does.Contain("对应的编译约束"));
        }

        [TestCase("com.liteframework.core")]
        [TestCase("com.liteframework.unity")]
        [TestCase("com.liteframework.ui.future")]
        public void AudioReverseDependenciesAreRejectedInManifestsAndEditorAssemblies(string package)
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            string directory = Path.Combine(_temporaryRoot, "Packages", package);
            Directory.CreateDirectory(directory);
            const string target = "com.liteframework.audio.future";
            File.WriteAllText(Path.Combine(directory, "package.json"),
                PackageJson(package).TrimEnd('}') + ",\"dependencies\":{\"" + target + "\":\"0.1.0\"}}");
            File.WriteAllText(Path.Combine(directory, "Editor.asmdef"),
                "{\"name\":\"LiteFramework.Sample.Editor\",\"includePlatforms\":[\"Editor\"]," +
                "\"references\":[\"LiteFramework.Audio.Future\"]}");

            string summary = Validate().BuildSummary("音频反向依赖");
            Assert.That(summary, Does.Contain("该包不得反向依赖音频插件"));
            Assert.That(summary, Does.Contain("该程序集不得反向依赖音频插件"));
        }

        [Test]
        public void ContentPluginsAllowOnlyTheirDeclaredInfrastructureBoundaries()
        {
            WritePackage("com.liteframework.core", "LiteFramework.Core", true, Array.Empty<string>());
            WritePackage("com.liteframework.unity", "LiteFramework.Unity", false, new[] { "LiteFramework.Core" });
            WritePackage("com.liteframework.localization.core", "LiteFramework.Localization.Core", true,
                new[] { "LiteFramework.Core" }, "com.liteframework.core");
            WritePackage("com.liteframework.localization.unity", "LiteFramework.Localization.Unity", false,
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "LiteFramework.Localization.Core", "Unity.TextMeshPro" },
                "com.liteframework.localization.core");
            WritePackage("com.liteframework.config.luban", "LiteFramework.Config.Luban", false,
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "Luban.Runtime", "UnityEngine.CoreModule" },
                "com.code-philosophy.luban");

            ValidationReport report = Validate();
            Assert.That(report.Success, Is.True, report.BuildSummary("内容插件"));
            Assert.That(report.WarningCount, Is.Zero);
        }

        [TestCase("com.liteframework.localization.core", "LiteFramework.Localization.Core",
            "com.unity.textmeshpro", "Unity.TextMeshPro")]
        [TestCase("com.liteframework.localization.unity", "LiteFramework.Localization.Unity",
            "com.code-philosophy.luban", "Luban.Runtime")]
        [TestCase("com.liteframework.config.luban", "LiteFramework.Config.Luban",
            "com.liteframework.localization.core", "LiteFramework.Localization.Core")]
        [TestCase("com.liteframework.config.luban", "LiteFramework.Config.Luban",
            "com.unity.textmeshpro", "Unity.TextMeshPro")]
        public void ContentPluginsRejectOutOfBoundaryDependencies(string packageName, string assemblyName,
            string forbiddenPackage, string forbiddenAssembly)
        {
            WritePackage(packageName, assemblyName, true, new[] { forbiddenAssembly }, forbiddenPackage);
            string summary = Validate().BuildSummary("内容插件");
            Assert.That(summary, Does.Contain("L1 内容 包清单依赖超出允许范围：" + forbiddenPackage));
            Assert.That(summary, Does.Contain("引用超出允许范围：" + forbiddenAssembly));
        }

        [Test]
        public void LocalizationCoreMustDisableEngineReferences()
        {
            WritePackage("com.liteframework.localization.core", "LiteFramework.Localization.Core", false,
                new[] { "LiteFramework.Core" });
            Assert.That(Validate().BuildSummary("本地化核心"), Does.Contain("noEngineReferences: true"));
        }

        [TestCase("com.liteframework.core", "LiteFramework.Core", "com.liteframework.localization.core", "LiteFramework.Localization.Core")]
        [TestCase("com.liteframework.unity", "LiteFramework.Unity", "com.liteframework.config.luban", "LiteFramework.Config.Luban")]
        public void LayerZeroRejectsContentPluginsInManifestAndEditorAssembly(string packageName, string assemblyName,
            string dependency, string reference)
        {
            WritePackage(packageName, assemblyName, true, Array.Empty<string>(), dependency);
            string directory = Path.Combine(_temporaryRoot, "Packages", packageName);
            File.WriteAllText(Path.Combine(directory, "Editor.asmdef"),
                "{\"name\":\"LiteFramework.Sample.Editor\",\"includePlatforms\":[\"Editor\"]," +
                "\"references\":[\"" + reference + "\"]}");

            string summary = Validate().BuildSummary("L0 反向依赖");
            Assert.That(summary, Does.Contain("L0 包清单依赖超出允许范围：" + dependency));
            Assert.That(summary, Does.Contain("L0 程序集不得反向依赖本地化或配置表插件"));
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

        private void WritePackage(string packageName, string assemblyName, bool noEngineReferences, string[] references,
            string dependency = null)
        {
            string directory = Path.Combine(_temporaryRoot, "Packages", packageName);
            Directory.CreateDirectory(Path.Combine(directory, "Runtime"));
            string manifest = PackageJson(packageName);
            if (dependency != null)
                manifest = manifest.TrimEnd('}') + ",\"dependencies\":{\"" + dependency + "\":\"0.1.0\"}}";
            File.WriteAllText(Path.Combine(directory, "package.json"), manifest);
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
