import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header>
      <h1><a routerLink="/">Lab results</a></h1>
      <p class="note">Synthetic data only</p>
    </header>
    <main>
      <router-outlet />
    </main>
  `,
})
export class App {}
