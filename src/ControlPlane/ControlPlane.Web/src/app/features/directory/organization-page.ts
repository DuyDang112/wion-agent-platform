import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { DirectoryList } from './directory-list';

@Component({
  imports: [DirectoryList, Icon, RouterLink],
  template: `
    @if (context.data()?.organizationAccess; as access) {
      <a class="back-link" routerLink="/"><wa-icon name="arrowLeft" [size]="16" /> All organizations</a>
      <header class="page-hero">
        <div><h1>{{ access.organization.name }}</h1><p>Open a project in this organization.</p></div>
        <span class="hero-icon"><wa-icon name="building" [size]="38" /></span>
      </header>
      <section aria-labelledby="projects-title">
        <h2 id="projects-title" class="section-title">Projects</h2>
        <wa-directory-list [orgId]="access.organization.id" [refreshKey]="access"
          emptyMessage="An organization administrator can create a project or grant you access to an existing project." />
      </section>
    }
  `,
})
export class OrganizationPage {
  protected readonly context = inject(ConsoleContext);
}
