using Vaelmoor;

using Xunit;

namespace Vaelmoor.Tests.Core;

public sealed class EventBusTests
{
    private static readonly int[] _sequentialOrder = new[] { 1, 2, 3 };
    private static readonly int[] _reusedSlotOrder = new[] { 2, 3 };

    private readonly record struct DamageEvent(int Amount);

    private sealed record QuestEvent(string Name);

    [Fact]
    public void PublishDeliversEventToSubscriber()
    {
        EventBus bus = new();
        int received = 0;
        bus.Subscribe<DamageEvent>(evt => received = evt.Amount);

        bus.Publish(new DamageEvent(7));

        Assert.Equal(7, received);
    }

    [Fact]
    public void PublishDeliversToEverySubscriberInOrder()
    {
        EventBus bus = new();
        List<int> order = new();
        bus.Subscribe<DamageEvent>(_ => order.Add(1));
        bus.Subscribe<DamageEvent>(_ => order.Add(2));
        bus.Subscribe<DamageEvent>(_ => order.Add(3));

        bus.Publish(new DamageEvent(1));

        Assert.Equal(_sequentialOrder, order);
    }

    [Fact]
    public void EventTypesAreIsolated()
    {
        EventBus bus = new();
        int damageCount = 0;
        int questCount = 0;
        bus.Subscribe<DamageEvent>(_ => damageCount++);
        bus.Subscribe<QuestEvent>(_ => questCount++);

        bus.Publish(new QuestEvent("intro"));

        Assert.Equal(0, damageCount);
        Assert.Equal(1, questCount);
    }

    [Fact]
    public void ReferenceTypeEventsReachSubscribers()
    {
        EventBus bus = new();
        string? name = null;
        bus.Subscribe<QuestEvent>(evt => name = evt.Name);

        bus.Publish(new QuestEvent("intro"));

        Assert.Equal("intro", name);
    }

    [Fact]
    public void PublishWithoutSubscribersDoesNothing()
    {
        EventBus bus = new();

        bus.Publish(new DamageEvent(1));

        Assert.Equal(0, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void UnsubscribeStopsDelivery()
    {
        EventBus bus = new();
        int received = 0;
        Action<DamageEvent> handler = evt => received += evt.Amount;
        bus.Subscribe(handler);

        Assert.Equal(1, bus.SubscriberCount<DamageEvent>());
        Assert.True(bus.Unsubscribe(handler));

        bus.Publish(new DamageEvent(5));

        Assert.Equal(0, received);
        Assert.Equal(0, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void UnsubscribeUnknownHandlerReturnsFalse()
    {
        EventBus bus = new();

        Assert.False(bus.Unsubscribe<DamageEvent>(_ => { }));

        bus.Subscribe<DamageEvent>(_ => { });
        Assert.False(bus.Unsubscribe<DamageEvent>(_ => { }));
    }

    [Fact]
    public void DuplicateSubscribeDeliversOnce()
    {
        EventBus bus = new();
        int received = 0;
        Action<DamageEvent> handler = _ => received++;
        bus.Subscribe(handler);
        bus.Subscribe(handler);

        bus.Publish(new DamageEvent(1));

        Assert.Equal(1, received);
        Assert.Equal(1, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void SlotFreedByUnsubscribeIsReused()
    {
        EventBus bus = new();
        List<int> order = new();
        Action<DamageEvent> first = _ => order.Add(1);
        Action<DamageEvent> third = _ => order.Add(3);
        bus.Subscribe(first);
        bus.Subscribe<DamageEvent>(_ => order.Add(2));
        bus.Unsubscribe(first);

        bus.Subscribe(third);
        bus.Publish(new DamageEvent(1));

        Assert.Equal(_reusedSlotOrder, order);
        Assert.Equal(2, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void SubscribeDuringPublishRunsOnNextPublishOnly()
    {
        EventBus bus = new();
        int lateCalls = 0;
        Action<DamageEvent> late = _ => lateCalls++;
        bus.Subscribe<DamageEvent>(_ => bus.Subscribe(late));

        bus.Publish(new DamageEvent(1));
        Assert.Equal(0, lateCalls);
        Assert.Equal(2, bus.SubscriberCount<DamageEvent>());

        bus.Publish(new DamageEvent(2));
        Assert.Equal(1, lateCalls);
        Assert.Equal(2, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void UnsubscribeDuringPublishAppliesAfterTheRunningPublish()
    {
        EventBus bus = new();
        int calls = 0;
        Action<DamageEvent> second = _ => calls += 10;
        bus.Subscribe<DamageEvent>(_ =>
        {
            bus.Unsubscribe(second);
            calls += 1;
        });
        bus.Subscribe(second);
        bus.Subscribe<DamageEvent>(_ => calls += 100);

        bus.Publish(new DamageEvent(1));
        Assert.Equal(111, calls);

        bus.Publish(new DamageEvent(2));
        Assert.Equal(212, calls);
    }

    [Fact]
    public void SubscribeAndUnsubscribeRejectNullHandlers()
    {
        EventBus bus = new();

        Assert.Throws<ArgumentNullException>(() => bus.Subscribe<DamageEvent>(null!));
        Assert.Throws<ArgumentNullException>(() => bus.Unsubscribe<DamageEvent>(null!));
    }

    [Fact]
    public void ClearRemovesAllSubscribers()
    {
        EventBus bus = new();
        int received = 0;
        bus.Subscribe<DamageEvent>(_ => received++);
        bus.Subscribe<QuestEvent>(_ => received++);

        bus.Clear();
        bus.Publish(new DamageEvent(1));
        bus.Publish(new QuestEvent("x"));

        Assert.Equal(0, received);
        Assert.Equal(0, bus.SubscriberCount<DamageEvent>());
    }

    [Fact]
    public void PublishAfterUnsubscribeAndResubscribeWorksAgain()
    {
        EventBus bus = new();
        int received = 0;
        Action<DamageEvent> handler = _ => received++;
        bus.Subscribe(handler);
        bus.Unsubscribe(handler);

        bus.Subscribe(handler);
        bus.Publish(new DamageEvent(1));

        Assert.Equal(1, received);
    }

    [Fact]
    public void PublishAndSubscribeDoNotAllocate()
    {
        EventBus bus = new();
        int received = 0;
        bus.Subscribe<DamageEvent>(evt => received += evt.Amount);
        bus.Subscribe<DamageEvent>(evt => received += evt.Amount);

        for (int i = 0; i < 100; i++)
        {
            bus.Publish(new DamageEvent(1));
        }

        // Warm up the allocation counter and the publish path so JIT/tiered compilation does not allocate during measurement.
        _ = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            bus.Publish(new DamageEvent(1));
        }

        int receivedBeforeMeasurement = received;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            bus.Publish(new DamageEvent(1));
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(2000, received - receivedBeforeMeasurement);
    }
}
