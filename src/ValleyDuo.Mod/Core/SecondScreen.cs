using System;

namespace ValleyDuo;

public enum TouchKind { Down, Move, Up, Cancel }

/// <param name="Late">The game was stuck when this happened and only gets to it now.</param>
public readonly record struct TouchPoint(TouchKind Kind, float X, float Y, bool Late = false);

/// <summary>The window on the other display. X and Y of touches run from 0 to 1 across it.</summary>
public interface ISecondScreen
{
    /// <summary>A window is up and has a size.</summary>
    bool Ready { get; }
    int Width { get; }
    int Height { get; }
    void Open();
    /// <summary>The first picture worth seeing is up. Until then a launcher that has something there keeps showing it.</summary>
    void Reveal();
    bool TryGetTouch(out TouchPoint touch);
    /// <summary>A buffer that isn't being shown right now, big enough for w x h RGBA pixels.</summary>
    byte[] Borrow(int w, int h);
    /// <summary>Shows the buffer from the last <see cref="Borrow"/>.</summary>
    void Show(int w, int h);
    void Close(bool endApp);
}
