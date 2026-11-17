import { extensionFor, formatBytes, formatDuration, pickRecordingMimeType } from './audio-utils';

describe('audio-utils', () => {
  it('escolhe o primeiro formato de gravação suportado', () => {
    expect(pickRecordingMimeType((t) => t.startsWith('audio/webm'))).toBe('audio/webm;codecs=opus');
    expect(pickRecordingMimeType((t) => t === 'audio/mp4')).toBe('audio/mp4');
    expect(pickRecordingMimeType(() => false)).toBeNull();
  });

  it('usa extensão coerente com o formato (a API confere tipo, extensão e assinatura)', () => {
    expect(extensionFor('audio/webm;codecs=opus')).toBe('webm');
    expect(extensionFor('audio/ogg')).toBe('ogg');
    expect(extensionFor('audio/mp4')).toBe('m4a');
  });

  it('formata duração e tamanho', () => {
    expect(formatDuration(65)).toBe('01:05');
    expect(formatDuration(3725)).toBe('1:02:05');
    expect(formatDuration(null)).toBe('—');
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(1536)).toBe('1,5 KB');
    expect(formatBytes(25 * 1024 * 1024)).toBe('25 MB');
  });
});
