// Responsibility: Defines the interface for querying logical input actions.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Contracts.Input
{
    public interface IInputService { bool TryGetValue(string action, out float value); }
}
