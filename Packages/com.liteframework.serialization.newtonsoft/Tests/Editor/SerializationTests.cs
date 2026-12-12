using System;
using System.IO;
using LiteFramework.Core.Save;
using NUnit.Framework;
using UnityEngine;

namespace LiteFramework.Serialization.Newtonsoft.Tests
{
    /// <summary>验证 Unity 结构体序列化和安全存档回退。</summary>
    public sealed class SerializationTests
    {
        [Test]
        public void UnityStructsRoundTripWithoutRecursiveProperties()
        {
            var serializer = new NewtonsoftJsonSerializer();
            Vector3 value = serializer.Deserialize<Vector3>(serializer.Serialize(new Vector3(1, 2, 3)));
            Assert.That(value, Is.EqualTo(new Vector3(1, 2, 3)));
            Bounds bounds = serializer.Deserialize<Bounds>(serializer.Serialize(new Bounds(Vector3.one, Vector3.one * 2)));
            Assert.That(bounds, Is.EqualTo(new Bounds(Vector3.one, Vector3.one * 2)));
        }

        [Test]
        public void AtomicStoreRotatesBackupAndJsonServiceFallsBackOnCorruptPrimary()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var store = new AtomicFileSaveStore(root);
            var service = new JsonSaveService(store, new NewtonsoftJsonSerializer());
            try
            {
                service.SaveAsync("profile", 4, 1).GetAwaiter().GetResult();
                service.SaveAsync("profile", 8, 1).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(root, "profile.sav"), "{");
                Assert.That(service.LoadAsync<int>("profile", 1).GetAwaiter().GetResult(), Is.EqualTo(4));
                Assert.Throws<ArgumentException>(() => store.ReadAsync("../outside").GetAwaiter().GetResult());
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void SaveServiceMigratesSchemaVersion()
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var service = new JsonSaveService(new AtomicFileSaveStore(root), new NewtonsoftJsonSerializer());
            try
            {
                service.SaveAsync("save", 5, 1).GetAwaiter().GetResult();
                Assert.That(service.LoadAsync<int>("save", 2, (version, value) => value + version).GetAwaiter().GetResult(), Is.EqualTo(6));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        [Test]
        public void CircularReferencesAreIgnoredAndPolymorphicTypesRequireWhitelist()
        {
            var circular = new Node();
            circular.Next = circular;
            var serializer = new NewtonsoftJsonSerializer();
            Assert.That(serializer.Serialize(circular), Does.Not.Contain("Next"));
            var open = new NewtonsoftJsonSerializer(new NewtonsoftSerializerOptions { AllowedTypes = new[] { typeof(string) } });
            Exception error = Assert.Catch<Exception>(() => open.Deserialize<object>(
                "{\"$type\":\"LiteFramework.Serialization.Newtonsoft.Tests.SerializationTests+Node, LiteFramework.Serialization.Newtonsoft.Tests\"}"));
            Assert.That(error.GetType().Name, Is.EqualTo("JsonSerializationException"));
        }

        /// <summary>表示包含循环引用的测试节点。</summary>
        public sealed class Node { public Node Next { get; set; } }

    }
}
