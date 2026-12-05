using System;

namespace Ruri.RipperHook.Attributes;

/// <summary>
/// The companyName and productName a game's players state when their packaging left a placeholder
/// productName: an install stating exactly these is that <see cref="GameType"/> member, at whatever
/// bundleVersion it states.
/// </summary>
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public sealed class ReportedAsAttribute(string company, string product) : Attribute
{
    public string Company { get; } = company;

    public string Product { get; } = product;
}
