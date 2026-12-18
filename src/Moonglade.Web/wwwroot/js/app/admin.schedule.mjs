export function writeSchedule(request, post, action, changes) {
    return request(`/api/schedule/${post.id}/${action}`, 'PUT', {
        expectedScheduleUtc: post.scheduledPublishTimeUtc ?? null,
        expectedModifiedUtc: post.lastModifiedUtc ?? null,
        ...changes
    }, { includeStatus: true });
}
