import { HttpTestingController } from '@angular/common/http/testing';
import { environment } from '../../../../../environments/environment';

/**
 * #163: the page reads the reserve positions of the wallets (`GET /funds`) with the free-funds report; a spec that does
 * not look at them answers the outstanding requests with an empty page before `verify()`.
 */
export function drainReservePositions(httpMock: HttpTestingController): void {
  httpMock
    .match((req) => req.url === `${environment.apiBaseUrl}/funds`)
    .filter((req) => !req.cancelled)
    .forEach((req) => req.flush({ data: [], pagination: { nextCursor: null, hasMore: false } }));
}
