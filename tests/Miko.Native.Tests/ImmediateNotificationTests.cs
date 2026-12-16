using Miko.Native.LocalNotifications;
using Shouldly;

namespace Miko.Native.Tests;

public class ImmediateNotificationTests
{
    [Fact]
    public async Task Validate_the_whole_batch_before_publishing_any_notification()
    {
        var service = new TestService();
        var now = new LocalNotification { Id = 1, Body = "Hello" };
        var later = new LocalNotification { Id = 2, Schedule = new() { At = DateTimeOffset.UtcNow.AddHours(1) } };
        await Should.ThrowAsync<PlatformNotSupportedException>(() => service.ScheduleAsync(new([now, later])));
        service.Published.ShouldBeEmpty();
        var result = await service.ScheduleAsync(new([now]));
        result.Notifications.Single().Id.ShouldBe(1);
        service.Published.Single().ShouldBe(1);
        await service.CancelAsync(new(result.Notifications));
        service.Published.ShouldBeEmpty();
    }

    private sealed class TestService : ImmediateNotificationService
    {
        internal readonly HashSet<int> Published = [];
        protected override Task<PermissionState> PermissionAsync(bool request) => Task.FromResult(PermissionState.Granted);
        protected override Task PublishAsync(LocalNotification notification)
        {
            Published.Add(notification.Id);
            return Task.CompletedTask;
        }
        protected override Task RemoveAsync(int? id)
        {
            if (id == null) Published.Clear();
            else Published.Remove(id.Value);
            return Task.CompletedTask;
        }
    }
}
