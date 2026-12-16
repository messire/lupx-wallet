import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { FieldComponent } from '../field/field.component';
import { SuggestInputComponent } from './suggest-input.component';

@Component({
  standalone: true,
  imports: [ReactiveFormsModule, FieldComponent, SuggestInputComponent],
  template: `<app-field label="Описание"><app-suggest-input [formControl]="control" [suggestions]="suggestions()" /></app-field>`,
})
class HostComponent {
  readonly control = new FormControl('', { nonNullable: true });
  readonly suggestions = signal<string[]>(['Guinness Draught', 'Budweiser']);
}

describe('SuggestInputComponent', () => {
  function setup() {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    const input = (fixture.nativeElement as HTMLElement).querySelector('input') as HTMLInputElement;
    const options = () => Array.from(document.querySelectorAll('[role="option"]')) as HTMLElement[];
    const key = (name: string) => {
      const event = new KeyboardEvent('keydown', { key: name, cancelable: true });
      input.dispatchEvent(event);
      fixture.detectChanges();
      return event;
    };
    return { fixture, input, options, key };
  }

  it('is a labelled combobox without maxlength, closed until focused', () => {
    const { fixture, input, options } = setup();
    expect(input.getAttribute('role')).toBe('combobox');
    expect(input.getAttribute('aria-autocomplete')).toBe('list');
    expect(input.id).toBe((fixture.nativeElement as HTMLElement).querySelector('label')?.getAttribute('for'));
    expect(input.hasAttribute('maxlength')).toBe(false);
    expect(options()).toHaveLength(0);
    input.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    expect(input.getAttribute('aria-expanded')).toBe('true');
    expect(options().map((option) => option.textContent?.trim())).toEqual(['Guinness Draught', 'Budweiser']);
  });

  it('accepts free text and hides a suggestion equal to it', () => {
    const { fixture, input, options } = setup();
    input.dispatchEvent(new Event('focus'));
    input.value = 'budweiser';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('budweiser');
    expect(options()).toHaveLength(0);
    expect(input.getAttribute('aria-expanded')).toBe('false');
  });

  it('picks with ArrowDown + Enter (no form submit) and closes with Escape', () => {
    const { fixture, input, options, key } = setup();
    input.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    key('ArrowDown');
    key('ArrowDown');
    expect(input.getAttribute('aria-activedescendant')).toBe(options()[1].id);
    const enter = key('Enter');
    expect(enter.defaultPrevented).toBe(true);
    expect(fixture.componentInstance.control.value).toBe('Budweiser');
    expect(input.value).toBe('Budweiser');
    expect(options()).toHaveLength(0);

    input.value = 'G';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(options().length).toBeGreaterThan(0);
    key('Escape');
    expect(options()).toHaveLength(0);
    expect(key('Enter').defaultPrevented).toBe(false);
  });

  it('hides at once the entries that no longer contain the text (case-insensitive)', () => {
    const { fixture, input, options } = setup();
    input.dispatchEvent(new Event('focus'));
    input.value = 'gu';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(options().map((option) => option.textContent?.trim())).toEqual(['Guinness Draught']);
  });

  it('picks with a click', () => {
    const { fixture, input, options } = setup();
    input.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    options()[0].click();
    fixture.detectChanges();
    expect(fixture.componentInstance.control.value).toBe('Guinness Draught');
  });
});
