import { fetch2 } from './httpService.mjs?v=1500';

export function writeSchedule(post, action, changes = {}) {
    return fetch2('/api/schedule/' + post.id + '/' + action, 'PUT', {
        expectedScheduleUtc: post.scheduledPublishTimeUtc ?? null,
        expectedModifiedUtc: post.lastModifiedUtc ?? null,
        ...changes
    }, { includeStatus: true });
}
