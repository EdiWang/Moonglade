namespace Moonglade.Features.Post;

internal static class PostViewLock
{
    private const int StripeCount = 64;
    private static readonly SemaphoreSlim[] Locks =
        Enumerable.Range(0, StripeCount).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    internal static SemaphoreSlim For(Guid postId) => Locks[(uint)postId.GetHashCode() % StripeCount];
}
