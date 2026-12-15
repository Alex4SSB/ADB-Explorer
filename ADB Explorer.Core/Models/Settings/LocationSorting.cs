using System.ComponentModel;

namespace ADB_Explorer.Models;

/// <summary>What a file list is sorted by; UserId and Version are the Apps drive's.</summary>
public enum SortingProperty
{
    Name,
    Date,
    Size,
    Type,
    UserId,
    Version,
}

/// <summary>The sort remembered for a folder when sorting per location is on.</summary>
public record struct DirSortingOption(SortingProperty Property, ListSortDirection Direction);
