using System;
using System.Collections.Generic;
using System.Reflection;
using LiteFramework.Core.Asset;
using NUnit.Framework;

namespace LiteFramework.Core.Tests
{
    /// <summary>验证资源键构造、默认值、序号比较和显式调用约束。</summary>
    public sealed class AssetKeyTests
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase(" \t\r\n")]
        [TestCase("\u3000")]
        public void ConstructorAndFactoryRejectBlankValues(string value)
        {
            Assert.That(Assert.Throws<ArgumentException>(() => new AssetKey(value)).ParamName, Is.EqualTo("value"));
            Assert.That(Assert.Throws<ArgumentException>(() => AssetKey.From(value)).ParamName, Is.EqualTo("value"));
        }

        [Test]
        public void ValidKeysPreserveTheOriginalString()
        {
            const string value = "  UI/界面\\Button  ";
            var key = new AssetKey(value);

            Assert.That(key.IsValid, Is.True);
            Assert.That(key.Value, Is.SameAs(value));
            Assert.That(key.ToString(), Is.SameAs(value));
            Assert.That(AssetKey.From(value), Is.EqualTo(key));
        }

        [Test]
        public void EmptyKeyMatchesDefaultAndSortsBeforeValidKeys()
        {
            AssetKey empty = AssetKey.Empty;
            Assert.That(empty.IsValid, Is.False);
            Assert.That(empty.Value, Is.Empty);
            Assert.That(empty.ToString(), Is.Empty);
            Assert.That(empty == default, Is.True);
            Assert.That(empty != default, Is.False);
            Assert.That(empty.CompareTo(default), Is.Zero);
            Assert.That(empty.GetHashCode(), Is.EqualTo(StringComparer.Ordinal.GetHashCode(string.Empty)));
            Assert.That(empty.CompareTo(new AssetKey("a")), Is.LessThan(0));
        }

        [Test]
        public void EqualityHashingAndOrderingUseOrdinalComparison()
        {
            var key = new AssetKey("UI/é");
            var same = AssetKey.From(new string(key.Value.ToCharArray()));
            var differentCase = new AssetKey("ui/é");
            var decomposed = new AssetKey("UI/e\u0301");
            var values = new Dictionary<AssetKey, int> { [key] = 1 };

            Assert.That(key.Equals(same), Is.True);
            Assert.That(key.Equals((object)same), Is.True);
            Assert.That(key.Equals(key.Value), Is.False);
            Assert.That(key.Equals(null), Is.False);
            Assert.That(key == same, Is.True);
            Assert.That(key != same, Is.False);
            Assert.That(key == differentCase, Is.False);
            Assert.That(key != differentCase, Is.True);
            Assert.That(key.Equals(decomposed), Is.False);
            Assert.That(key.GetHashCode(), Is.EqualTo(same.GetHashCode()));
            Assert.That(key.GetHashCode(), Is.EqualTo(StringComparer.Ordinal.GetHashCode(key.Value)));
            Assert.That(key.CompareTo(same), Is.Zero);
            Assert.That(key.CompareTo(differentCase), Is.LessThan(0));
            Assert.That(key.CompareTo(decomposed), Is.GreaterThan(0));
            Assert.That(values[same], Is.EqualTo(1));
            Assert.That(values.ContainsKey(differentCase), Is.False);
        }

        [Test]
        public void StringCannotConvertImplicitlyToAssetKey()
        {
            MethodInfo conversion = typeof(AssetKey).GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(string) }, null);
            Assert.That(conversion?.ReturnType, Is.Not.EqualTo(typeof(AssetKey)));
        }
    }
}
