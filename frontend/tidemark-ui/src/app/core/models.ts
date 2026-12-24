export interface Project {
  id: string;
  name: string;
  summary: string;
  status: string;
  currentObjective: string;
  nextAction: string;
  lastActivityAt: string;
  conversationCount: number;
}

export interface Note {
  id: string;
  content: string;
  createdAt: string;
}

export interface RecentConversation {
  id: string;
  title: string;
  source: string;
  updatedAt: string;
  messageCount: number;
}

export interface Dashboard {
  system: { aiConfigured: boolean };
  projects: Project[];
  selectedProject?: Project;
  notes: Note[];
  recentConversations: RecentConversation[];
}

export interface AssistantReply {
  conversationId: string;
  assistantText: string;
  createdAt: string;
}

export interface Line {
  role: 'user' | 'assistant';
  text: string;
  time: Date;
}

export interface Conversation {
  id: string;
  title: string;
  projectId?: string;
  messages: { role: 'user' | 'assistant'; content: string; createdAt: string }[];
}

export interface SearchResult {
  id: string;
  role: string;
  content: string;
  createdAt: string;
  conversationId: string;
  conversationTitle: string;
}

export type ProjectFields = Pick<Project, 'summary' | 'status' | 'currentObjective' | 'nextAction'>;
