import { Component, inject } from '@angular/core';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { DirectoryList } from './directory-list';

@Component({
  imports: [DirectoryList, Icon],
  template: `
    <header class="page-hero">
      <div><h1>Workspaces</h1><p>Choose an organization to open one of its projects.</p></div>
      <span class="hero-icon"><wa-icon name="layers" [size]="38" /></span>
    </header>
    <section aria-labelledby="organizations-title">
      <h2 id="organizations-title" class="section-title">Organizations</h2>
      <wa-directory-list [refreshKey]="context.data()" emptyMessage="Ask an administrator to grant you access to an organization or project." />
    </section>
  `,
})
export class WorkspacesPage {
  protected readonly context = inject(ConsoleContext);
}
