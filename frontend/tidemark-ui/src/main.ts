import { bootstrapApplication } from '@angular/platform-browser';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { App } from './app/app';
import { accessKeyInterceptor } from './app/core/access-key.interceptor';

bootstrapApplication(App, {
  providers: [provideHttpClient(withInterceptors([accessKeyInterceptor]))]
}).catch(error => console.error(error));
