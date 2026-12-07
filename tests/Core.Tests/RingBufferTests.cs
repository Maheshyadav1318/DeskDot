using DeskDot.Core.Engine;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class RingBufferTests
{
    [Fact]
    public void RingBuffer_WrapsAroundAndPreservesChronologicalOrder()
    {
        RingBuffer<int> buffer = new(60);

        for (int i = 1; i <= 75; i++)
        {
            buffer.Add(i);
        }

        Assert.Equal(60, buffer.Count);
        Assert.Equal(60, buffer.Capacity);
        Assert.Equal(75, buffer.Latest);

        int[] values = buffer.ToArray();
        Assert.Equal(60, values.Length);
        Assert.Equal(16, values[0]);
        Assert.Equal(75, values[^1]);
    }

    [Fact]
    public void RingBuffer_Clear_ResetsState()
    {
        RingBuffer<double> buffer = new(5);
        buffer.Add(1.5);
        buffer.Add(2.5);

        buffer.Clear();

        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.ToArray());
    }
}
