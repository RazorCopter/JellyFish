import { AsyncRoute } from '../../../../components/router/AsyncRoute';
import { AppType } from '../../../../constants/appType';

export const ASYNC_USER_ROUTES: AsyncRoute[] = [
    { path: 'about', type: AppType.Modern },
    { path: 'mypreferencesmenu', page: 'user/settings' },
    { path: 'quickconnect', page: 'quickConnect' },
    { path: 'requests', type: AppType.Modern },
    { path: 'search', page: 'search' },
    { path: 'title', type: AppType.Modern },
    { path: 'userprofile', page: 'user/userprofile' }
];
