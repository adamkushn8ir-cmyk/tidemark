import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AssistantReply, Conversation, Dashboard, HistoryLine, PickupItem, ProjectFields, SearchResult } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  verifyKey(key: string) {
    return this.http.post<{ authenticated: boolean }>('/api/auth/verify', {}, { headers: { 'X-Tidemark-Key': key } });
  }

  dashboard(projectId?: string) {
    return this.http.get<Dashboard>('/api/dashboard', { params: projectId ? { projectId } : {} });
  }

  createProject(name: string) {
    return this.http.post<{ id: string }>('/api/projects', { name });
  }

  updateProject(id: string, fields: ProjectFields) {
    return this.http.patch<void>(`/api/projects/${id}`, fields);
  }

  deleteProject(id: string) {
    return this.http.delete<void>(`/api/projects/${id}`);
  }

  /** Ticks the next step off. `next` is what follows it, or empty for nothing yet. */
  stepDone(id: string, next: string) {
    return this.http.post<void>(`/api/projects/${id}/done`, { next });
  }

  history(id: string) {
    return this.http.get<HistoryLine[]>(`/api/projects/${id}/history`);
  }

  pickup() {
    return this.http.get<PickupItem[]>('/api/pickup');
  }

  addNote(projectId: string, content: string) {
    return this.http.post<void>(`/api/projects/${projectId}/notes`, { content });
  }

  deleteNote(projectId: string, noteId: string) {
    return this.http.delete<void>(`/api/projects/${projectId}/notes/${noteId}`);
  }

  conversation(id: string) {
    return this.http.get<Conversation>(`/api/conversations/${id}`);
  }

  sendMessage(projectId: string | undefined, conversationId: string | undefined, text: string) {
    return this.http.post<AssistantReply>('/api/assistant/message', { projectId, conversationId, text });
  }

  importHistory(file: File) {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<{ conversations: number; messages: number; skipped: number }>('/api/import/chatgpt', form);
  }

  search(query: string, projectId?: string) {
    return this.http.post<SearchResult[]>('/api/search', { query, projectId });
  }
}
