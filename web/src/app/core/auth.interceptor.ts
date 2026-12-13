import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { Session } from './session';

/**
 * The session travels in an HttpOnly cookie (design 10.1), so every call carries credentials and
 * the app never sees a token. A 401 means the session is gone; a 403 on a member route means the
 * terms gate closed, so the session is re-read rather than guessed at.
 */
export const credentialsInterceptor: HttpInterceptorFn = (request, next) =>
  next(request.clone({ withCredentials: true }));

export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(Session);

  return next(request).pipe(
    catchError((error: HttpErrorResponse) => {
      const isSignIn = request.url.includes('/api/accounts/sign-in');

      if (error.status === 401 && !isSignIn) {
        session.markSignedOut();
      }

      if (error.status === 403 && !request.url.includes('/api/accounts/')) {
        // The member policy refused: most likely a terms version the account has not accepted yet.
        void session.refresh();
      }

      return throwError(() => error);
    }),
  );
};
