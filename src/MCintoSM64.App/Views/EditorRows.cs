using Avalonia.Media.Imaging;
using MCintoSM64.Core.Models;

namespace MCintoSM64.App.Views;

/// <summary>One row of the block list: original block, count, mapping and texture.</summary>
public sealed record BlockRow(
    string Short,
    string Name,
    int Count,
    string Target,
    string Shape,
    string Surface,
    Bitmap? Thumb);

/// <summary>One row of the object list. Coordinates are text so they can be edited in place.</summary>
public sealed record ObjectRow(
    PlacedObject Object,
    int Index,
    string Label,
    string X,
    string Y,
    string Z,
    string Facing);
