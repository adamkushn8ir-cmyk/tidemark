import { DatePipe } from '@angular/common';
import { Component, ElementRef, OnDestroy, OnInit, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from './core/api.service';
import { Dashboard, HistoryLine, Line, Note, PickupItem, Project, ProjectFields, SearchResult } from './core/models';
import { RealtimeVoiceService } from './core/realtime-voice.service';

const KEY = 'tidemark-access-key';

@Component({
  selector: 'app-root',
  imports: [DatePipe, FormsModule],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App implements OnInit, OnDestroy {
  private readonly api = inject(ApiService);
  private readonly voice = inject(RealtimeVoiceService);
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');

  readonly signedIn = signal(false);
  readonly busy = signal(false);
  readonly message = signal('');
  readonly dashboard = signal<Dashboard | null>(null);
  readonly project = signal<Project | undefined>(undefined);
  readonly lines = signal<Line[]>([]);
  readonly results = signal<SearchResult[] | null>(null);
  readonly editing = signal<ProjectFields | null>(null);
  readonly history = signal<HistoryLine[]>([]);
  readonly allHistory = signal(false);
  readonly pickup = signal<PickupItem[] | null>(null);
  readonly ticking = signal(false);
  readonly voiceOn = signal(false);
  readonly voiceState = signal('');
  readonly level = signal(0);

  accessKey = '';
  draft = '';
  query = '';
  newProject = '';
  newNote = '';
  nextStep = '';

  /** Asked with one press from an empty conversation. */
  readonly asks = ['Where did I get to?', "What's next?", 'What have I done so far?'];
  conversationId?: string;

  ngOnInit(): void {
    const stored = localStorage.getItem(KEY);
    if (stored) {
      this.accessKey = stored;
      this.signIn();
    }
  }

  ngOnDestroy(): void {
    this.voice.stop(false);
  }

  signIn(): void {
    const key = this.accessKey.trim();
    if (!key) return;
    this.busy.set(true);
    this.api.verifyKey(key).subscribe({
      next: () => {
        localStorage.setItem(KEY, key);
        this.message.set('');
        this.signedIn.set(true);
        this.load();
      },
      error: error => {
        localStorage.removeItem(KEY);
        this.fail(error, 'Could not reach the server.');
      }
    });
  }

  signOut(): void {
    this.stopVoice();
    localStorage.removeItem(KEY);
    this.accessKey = '';
    this.lines.set([]);
    this.dashboard.set(null);
    this.signedIn.set(false);
  }

  load(projectId?: string): void {
    this.busy.set(true);
    this.api.dashboard(projectId).subscribe({
      next: data => {
        this.dashboard.set(data);
        this.project.set(data.selectedProject);
        this.busy.set(false);
        this.loadHistory(data.selectedProject);
      },
      error: error => this.fail(error, 'Could not load your projects.')
    });
  }

  choose(project: Project): void {
    this.startNew();
    this.editing.set(null);
    this.ticking.set(false);
    this.allHistory.set(false);
    this.load(project.id);
  }

  private loadHistory(project?: Project): void {
    if (!project) {
      this.history.set([]);
      return;
    }
    this.api.history(project.id).subscribe({
      next: lines => this.history.set(lines),
      error: () => this.history.set([])
    });
  }

  /** Ticks the next step off and sets what follows it, which may be nothing yet. */
  stepDone(project: Project): void {
    this.api.stepDone(project.id, this.nextStep.trim()).subscribe({
      next: () => {
        this.nextStep = '';
        this.ticking.set(false);
        this.load(project.id);
      },
      error: error => this.fail(error, 'Could not tick that off.')
    });
  }

  showPickup(): void {
    this.api.pickup().subscribe({
      next: list => {
        this.results.set(null);
        this.pickup.set(list);
      },
      error: error => this.fail(error, 'Could not work out what to pick up.')
    });
  }

  pick(item: PickupItem): void {
    const project = this.dashboard()?.projects.find(candidate => candidate.id === item.id);
    if (project) this.choose(project);
  }

  ask(question: string): void {
    this.draft = question;
    this.send();
  }

  closedNames(list: PickupItem[]): string {
    return list.filter(item => item.closed).map(item => item.name).join(', ');
  }

  quiet(days: number): string {
    return days === 0 ? 'Touched in the last day' : days === 1 ? 'Quiet for a day' : `Quiet for ${days} days`;
  }

  /** A line of history in a few words. The words after the label are always the user's own. */
  said(line: HistoryLine): string {
    switch (line.kind) {
      case 'done': return `Done: ${line.text}`;
      case 'next': return line.text ? `Next: ${line.text}` : 'Next step cleared';
      case 'status': return `Status: ${line.before} → ${line.text}`;
      case 'aim': return line.text ? `Aim: ${line.text}` : 'Aim cleared';
      case 'note': return `Note: ${line.text}`;
      default: return 'Started';
    }
  }

  addProject(): void {
    const name = this.newProject.trim();
    if (!name) return;
    this.api.createProject(name).subscribe({
      next: created => {
        this.newProject = '';
        this.startNew();
        this.load(created.id);
      },
      error: error => this.fail(error, 'Could not add the project.')
    });
  }

  edit(project: Project): void {
    const { summary, status, currentObjective, nextAction } = project;
    this.editing.set({ summary, status, currentObjective, nextAction });
  }

  save(project: Project, fields: ProjectFields): void {
    this.api.updateProject(project.id, fields).subscribe({
      next: () => {
        this.editing.set(null);
        this.load(project.id);
      },
      error: error => this.fail(error, 'Could not save the project.')
    });
  }

  removeProject(project: Project): void {
    this.api.deleteProject(project.id).subscribe({
      next: () => {
        this.editing.set(null);
        this.startNew();
        this.load();
      },
      error: error => this.fail(error, 'Could not delete the project.')
    });
  }

  addNote(project: Project): void {
    const content = this.newNote.trim();
    if (!content) return;
    this.api.addNote(project.id, content).subscribe({
      next: () => {
        this.newNote = '';
        this.load(project.id);
      },
      error: error => this.fail(error, 'Could not save the note.')
    });
  }

  removeNote(project: Project, note: Note): void {
    this.api.deleteNote(project.id, note.id).subscribe({
      next: () => this.load(project.id),
      error: error => this.fail(error, 'Could not delete the note.')
    });
  }

  startNew(): void {
    this.stopVoice();
    this.conversationId = undefined;
    this.lines.set([]);
    this.results.set(null);
    this.pickup.set(null);
    this.message.set('');
  }

  open(conversationId: string): void {
    this.stopVoice();
    this.api.conversation(conversationId).subscribe({
      next: conversation => {
        this.conversationId = conversation.id;
        this.results.set(null);
        this.pickup.set(null);
        this.lines.set(conversation.messages.map(m => ({ role: m.role, text: m.content, time: new Date(m.createdAt) })));
        this.scroll();
      },
      error: error => this.fail(error, 'Could not open that conversation.')
    });
  }

  send(): void {
    const text = this.draft.trim();
    if (!text || this.busy()) return;
    this.draft = '';
    this.message.set('');
    this.busy.set(true);
    this.results.set(null);
    this.pickup.set(null);
    this.add('user', text);

    this.api.sendMessage(this.project()?.id, this.conversationId, text).subscribe({
      next: reply => {
        this.conversationId = reply.conversationId;
        this.add('assistant', reply.assistantText);
        this.load(this.project()?.id);
      },
      error: error => this.fail(error, 'That message was not answered.')
    });
  }

  enter(event: Event): void {
    if ((event as KeyboardEvent).shiftKey) return;
    event.preventDefault();
    this.send();
  }

  search(): void {
    const query = this.query.trim();
    if (!query) {
      this.results.set(null);
      return;
    }
    this.api.search(query).subscribe({
      next: results => {
        this.pickup.set(null);
        this.results.set(results);
      },
      error: error => this.fail(error, 'The search did not work.')
    });
  }

  importHistory(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.busy.set(true);
    this.message.set(`Importing ${file.name}…`);
    this.api.importHistory(file).subscribe({
      next: result => {
        this.message.set(`Imported ${result.conversations} conversations. Skipped ${result.skipped}.`);
        this.load(this.project()?.id);
      },
      error: error => this.fail(error, 'The import did not work.')
    });
  }

  async toggleVoice(): Promise<void> {
    if (this.voiceOn()) {
      this.stopVoice();
      return;
    }
    this.message.set('');
    this.voiceOn.set(true);
    try {
      await this.voice.start(this.project()?.id, this.accessKey, {
        onState: state => this.voiceState.set(state),
        onLevel: level => this.level.set(level),
        onUserTranscript: text => this.add('user', text),
        onAssistantTranscript: text => this.stream(text),
        onError: message => this.message.set(message),
        onClosed: () => this.voiceEnded()
      });
    } catch {
      this.voiceEnded();
    }
  }

  private stopVoice(): void {
    this.voice.stop(false);
    this.voiceEnded();
  }

  private voiceEnded(): void {
    this.voiceOn.set(false);
    this.voiceState.set('');
    this.level.set(0);
  }

  /** A spoken reply arrives in growing pieces, so each one replaces the last. */
  private stream(text: string): void {
    const last = this.lines().at(-1);
    if (last?.role === 'assistant') {
      this.lines.update(lines => [...lines.slice(0, -1), { ...last, text }]);
      this.scroll();
    } else {
      this.add('assistant', text);
    }
  }

  private add(role: Line['role'], text: string): void {
    this.lines.update(lines => [...lines, { role, text, time: new Date() }]);
    this.scroll();
  }

  private scroll(): void {
    setTimeout(() => {
      const element = this.log()?.nativeElement;
      element?.scrollTo({ top: element.scrollHeight });
    });
  }

  private fail(error: { error?: { error?: string; detail?: string } }, fallback: string): void {
    this.busy.set(false);
    this.message.set(error?.error?.error ?? error?.error?.detail ?? fallback);
  }
}
