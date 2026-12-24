import { Injectable } from '@angular/core';

export interface RealtimeCallbacks {
  onState: (state: string) => void;
  onUserTranscript: (text: string) => void;
  onAssistantTranscript: (text: string, complete: boolean) => void;
  onLevel: (level: number) => void;
  onError: (message: string) => void;
  onClosed: () => void;
}

@Injectable({ providedIn: 'root' })
export class RealtimeVoiceService {
  private peer?: RTCPeerConnection;
  private stream?: MediaStream;
  private audio?: HTMLAudioElement;
  private dataChannel?: RTCDataChannel;
  private audioContext?: AudioContext;
  private analyser?: AnalyserNode;
  private levelFrame?: number;
  private reconnectTimer?: number;
  private disconnectGraceTimer?: number;
  private assistantBuffer = '';
  private stopping = false;
  private reconnectAttempts = 0;
  private readonly maxReconnectAttempts = 3;
  private activeProjectId?: string;
  private activeAccessKey = '';
  private callbacks?: RealtimeCallbacks;
  private generation = 0;

  async start(projectId: string | undefined, accessKey: string, callbacks: RealtimeCallbacks): Promise<void> {
    if (this.peer || this.stream) return;

    const generation = ++this.generation;
    this.stopping = false;
    this.reconnectAttempts = 0;
    this.activeProjectId = projectId;
    this.activeAccessKey = accessKey;
    this.callbacks = callbacks;
    callbacks.onState('Asking for the microphone');

    try {
      const requestedStream = await navigator.mediaDevices.getUserMedia({
        audio: {
          echoCancellation: true,
          noiseSuppression: true,
          autoGainControl: true,
          channelCount: 1
        }
      });

      if (this.stopping || generation !== this.generation) {
        requestedStream.getTracks().forEach(mediaTrack => mediaTrack.stop());
        throw new DOMException('Voice session cancelled.', 'AbortError');
      }

      this.stream = requestedStream;
      const track = this.stream.getAudioTracks()[0];
      if (!track) throw new Error('No microphone audio track was available.');
      track.enabled = true;
      track.onended = () => {
        if (!this.stopping) this.fail('The microphone was disconnected or permission was withdrawn.');
      };

      this.startLevelMeter(this.stream, callbacks);
      await this.connect(projectId, accessKey, callbacks);
    } catch (error) {
      this.stop(false);
      const message = error instanceof Error ? error.message : 'Could not start the voice session.';
      if (!(error instanceof DOMException && error.name === 'AbortError')) callbacks.onError(message);
      throw error;
    }
  }

  stop(notify = true): void {
    this.generation += 1;
    this.stopping = true;
    if (this.reconnectTimer) window.clearTimeout(this.reconnectTimer);
    if (this.disconnectGraceTimer) window.clearTimeout(this.disconnectGraceTimer);
    if (this.levelFrame) window.cancelAnimationFrame(this.levelFrame);

    this.dataChannel?.close();
    this.peer?.getSenders().forEach(sender => sender.track && (sender.track.enabled = false));
    this.peer?.close();
    this.stream?.getTracks().forEach(track => track.stop());

    if (this.audio) {
      this.audio.pause();
      this.audio.srcObject = null;
      this.audio.remove();
    }

    void this.audioContext?.close();
    this.callbacks?.onLevel(0);

    this.dataChannel = undefined;
    this.peer = undefined;
    this.stream = undefined;
    this.audio = undefined;
    this.audioContext = undefined;
    this.analyser = undefined;
    this.levelFrame = undefined;
    this.reconnectTimer = undefined;
    this.disconnectGraceTimer = undefined;
    this.assistantBuffer = '';
    this.reconnectAttempts = 0;

    if (notify) this.callbacks?.onClosed();
    this.callbacks = undefined;
    this.activeProjectId = undefined;
    this.activeAccessKey = '';
  }

  private async connect(projectId: string | undefined, accessKey: string, callbacks: RealtimeCallbacks): Promise<void> {
    callbacks.onState(this.reconnectAttempts ? `Reconnecting ${this.reconnectAttempts}/${this.maxReconnectAttempts}` : 'Connecting');

    this.disposePeerOnly();
    const peer = new RTCPeerConnection();
    this.peer = peer;

    peer.onconnectionstatechange = () => {
      const state = peer.connectionState;

      if (state === 'connected') {
        if (this.reconnectTimer) window.clearTimeout(this.reconnectTimer);
        if (this.disconnectGraceTimer) window.clearTimeout(this.disconnectGraceTimer);
        this.reconnectTimer = undefined;
        this.disconnectGraceTimer = undefined;
        this.reconnectAttempts = 0;
        callbacks.onState('Listening');
        return;
      }

      // Chrome can briefly report `disconnected` while ICE is still recovering.
      // Destroying the peer immediately here caused the one-second mic shutdown.
      if (state === 'disconnected' && !this.stopping) {
        callbacks.onState('Connection dropped, waiting');
        if (!this.disconnectGraceTimer) {
          this.disconnectGraceTimer = window.setTimeout(() => {
            this.disconnectGraceTimer = undefined;
            if (!this.stopping && this.peer === peer && peer.connectionState === 'disconnected') {
              this.scheduleReconnect('Realtime connection remained disconnected.');
            }
          }, 8000);
        }
        return;
      }

      if (state === 'failed' && !this.stopping) {
        this.scheduleReconnect('Realtime connection failed.');
      }

      // `closed` is expected when we replace a peer during recovery. Only the
      // explicit stop() path should tell the UI that the whole voice session ended.
    };

    peer.oniceconnectionstatechange = () => {
      const iceState = peer.iceConnectionState;
      if ((iceState === 'connected' || iceState === 'completed') && this.disconnectGraceTimer) {
        window.clearTimeout(this.disconnectGraceTimer);
        this.disconnectGraceTimer = undefined;
      }
      if (iceState === 'failed' && !this.stopping) {
        this.scheduleReconnect('The audio route failed.');
      }
    };

    this.audio = document.createElement('audio');
    this.audio.autoplay = true;
    this.audio.setAttribute('aria-hidden', 'true');
    this.audio.style.display = 'none';
    document.body.appendChild(this.audio);

    peer.ontrack = event => {
      const stream = event.streams[0];
      if (!stream || !this.audio) return;
      this.audio.srcObject = stream;
      void this.audio.play().catch(() => callbacks.onState('Click anywhere to hear the reply'));
    };

    const localStream = this.stream;
    const track = localStream?.getAudioTracks()[0];
    if (!localStream || !track || track.readyState !== 'live') throw new Error('The microphone stream ended before the voice link was created.');
    track.enabled = true;
    peer.addTrack(track, localStream);

    const dataChannel = peer.createDataChannel('oai-events');
    this.dataChannel = dataChannel;
    dataChannel.onopen = () => {
      callbacks.onState('Listening');
      this.send({
        type: 'session.update',
        session: {
          type: 'realtime',
          audio: {
            input: {
              turn_detection: {
                type: 'semantic_vad',
                eagerness: 'low',
                create_response: true,
                interrupt_response: true
              }
            }
          }
        }
      });
    };
    dataChannel.onmessage = event => {
      try {
        this.handleEvent(JSON.parse(event.data) as Record<string, unknown>, callbacks);
      } catch {
        callbacks.onError('A malformed Realtime event was received.');
      }
    };
    dataChannel.onerror = () => {
      if (!this.stopping) this.scheduleReconnect('The Realtime event channel reported an error.');
    };
    dataChannel.onclose = () => {
      // Ignore the close emitted while disposePeerOnly() intentionally replaces
      // a peer. For a live peer, allow a short grace period before reconnecting.
      if (this.stopping || this.peer !== peer || peer.connectionState === 'closed') return;
      window.setTimeout(() => {
        if (!this.stopping && this.peer === peer && this.dataChannel?.readyState === 'closed') {
          this.scheduleReconnect('The Realtime event channel closed unexpectedly.');
        }
      }, 1500);
    };

    const offer = await peer.createOffer({ offerToReceiveAudio: true });
    await peer.setLocalDescription(offer);
    if (!offer.sdp) throw new Error('The browser did not create an SDP offer.');

    const suffix = projectId ? `?projectId=${encodeURIComponent(projectId)}` : '';
    const response = await fetch(`/api/realtime/session${suffix}`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/sdp',
        'X-Tidemark-Key': accessKey
      },
      body: offer.sdp
    });

    if (!response.ok) {
      const detail = await response.text();
      throw new Error(detail || `Voice session failed with HTTP ${response.status}.`);
    }

    const answerSdp = await response.text();
    await peer.setRemoteDescription({ type: 'answer', sdp: answerSdp });
  }

  private scheduleReconnect(reason: string): void {
    if (this.stopping || this.reconnectTimer) return;
    if (this.reconnectAttempts >= this.maxReconnectAttempts) {
      this.fail(`${reason} Automatic recovery was unsuccessful.`);
      return;
    }

    this.reconnectAttempts += 1;
    this.callbacks?.onState(`Reconnecting ${this.reconnectAttempts}/${this.maxReconnectAttempts}`);
    this.reconnectTimer = window.setTimeout(() => {
      this.reconnectTimer = undefined;
      if (this.stopping || !this.callbacks) return;
      void this.connect(this.activeProjectId, this.activeAccessKey, this.callbacks).catch(error => {
        const message = error instanceof Error ? error.message : reason;
        this.scheduleReconnect(message);
      });
    }, 900 * this.reconnectAttempts);
  }

  private fail(message: string): void {
    const callbacks = this.callbacks;
    this.stop(false);
    callbacks?.onError(message);
    callbacks?.onClosed();
  }

  private disposePeerOnly(): void {
    if (this.disconnectGraceTimer) window.clearTimeout(this.disconnectGraceTimer);
    this.disconnectGraceTimer = undefined;
    if (this.dataChannel) {
      this.dataChannel.onopen = null;
      this.dataChannel.onmessage = null;
      this.dataChannel.onerror = null;
      this.dataChannel.onclose = null;
      this.dataChannel.close();
    }
    if (this.peer) {
      this.peer.ontrack = null;
      this.peer.onconnectionstatechange = null;
      this.peer.oniceconnectionstatechange = null;
      this.peer.close();
    }
    if (this.audio) {
      this.audio.pause();
      this.audio.srcObject = null;
      this.audio.remove();
    }
    this.dataChannel = undefined;
    this.peer = undefined;
    this.audio = undefined;
    this.assistantBuffer = '';
  }

  private send(event: object): void {
    if (this.dataChannel?.readyState === 'open') {
      this.dataChannel.send(JSON.stringify(event));
    }
  }

  private startLevelMeter(stream: MediaStream, callbacks: RealtimeCallbacks): void {
    const AudioContextCtor = window.AudioContext;
    this.audioContext = new AudioContextCtor();
    void this.audioContext.resume();
    const source = this.audioContext.createMediaStreamSource(stream);
    this.analyser = this.audioContext.createAnalyser();
    this.analyser.fftSize = 256;
    this.analyser.smoothingTimeConstant = 0.78;
    source.connect(this.analyser);

    const samples = new Uint8Array(this.analyser.frequencyBinCount);
    const measure = () => {
      if (!this.analyser || this.stopping) return;
      this.analyser.getByteFrequencyData(samples);
      const average = samples.reduce((sum, sample) => sum + sample, 0) / Math.max(samples.length, 1);
      callbacks.onLevel(Math.min(1, average / 95));
      this.levelFrame = window.requestAnimationFrame(measure);
    };
    measure();
  }

  private handleEvent(event: Record<string, unknown>, callbacks: RealtimeCallbacks): void {
    const type = typeof event['type'] === 'string' ? event['type'] : '';

    if (type === 'session.created' || type === 'session.updated') {
      callbacks.onState('Listening');
      return;
    }

    if (type === 'conversation.item.input_audio_transcription.completed') {
      const transcript = typeof event['transcript'] === 'string' ? event['transcript'] : '';
      if (transcript.trim()) callbacks.onUserTranscript(transcript.trim());
      return;
    }

    if (type === 'response.output_audio_transcript.delta') {
      const delta = typeof event['delta'] === 'string' ? event['delta'] : '';
      this.assistantBuffer += delta;
      callbacks.onAssistantTranscript(this.assistantBuffer, false);
      callbacks.onState('Answering');
      return;
    }

    if (type === 'response.output_audio_transcript.done') {
      const transcript = typeof event['transcript'] === 'string' ? event['transcript'] : this.assistantBuffer;
      if (transcript.trim()) callbacks.onAssistantTranscript(transcript.trim(), true);
      this.assistantBuffer = '';
      return;
    }

    if (type === 'input_audio_buffer.speech_started') callbacks.onState('Hearing you');
    if (type === 'input_audio_buffer.speech_stopped') callbacks.onState('Working it out');
    if (type === 'response.created') callbacks.onState('Thinking');
    if (type === 'response.output_audio.done' || type === 'response.done' || type === 'response.cancelled') {
      callbacks.onState('Listening');
    }

    if (type === 'error') {
      const error = event['error'];
      const message = typeof error === 'object' && error !== null && 'message' in error
        ? String((error as Record<string, unknown>)['message'])
        : JSON.stringify(error ?? event);
      callbacks.onError(message);
    }
  }
}
