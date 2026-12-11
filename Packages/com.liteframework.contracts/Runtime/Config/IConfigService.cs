// Responsibility: Defines the interface for querying typed configuration values.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Contracts.Config
{
    public interface IConfigService { bool TryGet<T>(string key, out T value); }
}
