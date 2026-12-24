import { HttpInterceptorFn } from '@angular/common/http';

export const accessKeyInterceptor: HttpInterceptorFn = (request, next) => {
  const accessKey = localStorage.getItem('tidemark-access-key');
  if (!accessKey || request.url.startsWith('https://')) return next(request);
  return next(request.clone({ setHeaders: { 'X-Tidemark-Key': accessKey } }));
};
