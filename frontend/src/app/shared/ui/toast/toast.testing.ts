import { TestBed } from '@angular/core/testing';
import { ToastService, ToastTone } from './toast.service';

/** Messages of the app-wide toast layer (#135), oldest first — `<app-toast>` renders nothing in the page itself. */
export function shownToasts(): string[] {
  return TestBed.inject(ToastService).toasts().map((toast) => toast.message);
}

/** The shown toast with this message (its tone), or undefined. */
export function shownToast(message: string): { message: string; tone: ToastTone } | undefined {
  return TestBed.inject(ToastService).toasts().find((toast) => toast.message === message);
}
