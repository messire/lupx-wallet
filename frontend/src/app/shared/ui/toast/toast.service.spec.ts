import { TestBed } from '@angular/core/testing';
import { ToastService } from './toast.service';

describe('ToastService (#135)', () => {
  let service: ToastService;

  beforeEach(() => {
    service = TestBed.inject(ToastService);
  });

  it('keeps toasts oldest first, each with its own id', () => {
    const a = service.show({ message: 'A', tone: 'success', autoDismiss: true });
    const b = service.show({ message: 'B', tone: 'error', autoDismiss: false });

    expect(service.toasts().map((toast) => toast.message)).toEqual(['A', 'B']);
    expect(a).not.toBe(b);
  });

  it('a replacement takes the place of the shown toast under a new id; an unknown id appends', () => {
    const a = service.show({ message: 'A', tone: 'success', autoDismiss: true });
    service.show({ message: 'B', tone: 'success', autoDismiss: true });
    const a2 = service.show({ message: 'A again', tone: 'success', autoDismiss: true }, a);

    expect(service.toasts().map((toast) => toast.message)).toEqual(['A again', 'B']);
    expect(a2).not.toBe(a);

    service.show({ message: 'C', tone: 'info', autoDismiss: true }, 999);
    expect(service.toasts().map((toast) => toast.message)).toEqual(['A again', 'B', 'C']);
  });

  it('dismiss removes the toast and notifies its owner once; remove does not notify', () => {
    let dismissed = 0;
    const a = service.show({ message: 'A', tone: 'success', autoDismiss: true, onDismiss: () => dismissed++ });
    const b = service.show({ message: 'B', tone: 'success', autoDismiss: true, onDismiss: () => dismissed++ });

    service.dismiss(a);
    service.dismiss(a);
    service.remove(b);

    expect(dismissed).toBe(1);
    expect(service.toasts()).toEqual([]);
  });
});
