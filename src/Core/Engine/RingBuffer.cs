using System;
using System.Collections.Generic;

namespace DeskDot.Core.Engine;

public sealed class RingBuffer<T>
{
    private readonly T[] _buffer;
    private int _head;
    private int _count;

    public RingBuffer(int capacity = 60)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        }

        _buffer = new T[capacity];
    }

    public int Capacity => _buffer.Length;

    public int Count => _count;

    public T? Latest => _count == 0
        ? default
        : _buffer[(_head - 1 + _buffer.Length) % _buffer.Length];

    public void Add(T item)
    {
        _buffer[_head] = item;
        _head = (_head + 1) % _buffer.Length;
        if (_count < _buffer.Length)
        {
            _count++;
        }
    }

    public void Clear()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        _head = 0;
        _count = 0;
    }

    public T[] ToArray()
    {
        if (_count == 0)
        {
            return [];
        }

        T[] result = new T[_count];
        int start = (_head - _count + _buffer.Length) % _buffer.Length;
        for (int i = 0; i < _count; i++)
        {
            result[i] = _buffer[(start + i) % _buffer.Length];
        }

        return result;
    }

    public void CopyTo(List<T> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();
        if (_count == 0)
        {
            return;
        }

        destination.EnsureCapacity(_count);
        int start = (_head - _count + _buffer.Length) % _buffer.Length;
        for (int i = 0; i < _count; i++)
        {
            destination.Add(_buffer[(start + i) % _buffer.Length]);
        }
    }
}
