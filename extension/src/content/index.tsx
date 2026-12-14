import type { AnalyzeResult, ProgressMessage, RequestMessage } from '../shared/messages';
import { loadSettings, onSettingsChanged } from '../shared/settings';
import { describeAiState } from '../shared/types';
import { ContentController } from './controller';

/** Content script entry point for https://www.kleinanzeigen.de/*. */
async function main(): Promise<void> {
  const settings = await loadSettings();
  const controller = new ContentController(document, settings, (message: RequestMessage) =>
    chrome.runtime.sendMessage<RequestMessage, AnalyzeResult>(message),
  );
  controller.start();
  // While the server's AI starts (first check of a session), the waiting badges say so.
  chrome.runtime.onMessage.addListener((message: ProgressMessage, sender) => {
    if (sender.id === chrome.runtime.id && message.type === 'aiProgress') {
      controller.store.setAiNotice(message.status ? describeAiState(message.status) : null);
    }
    return false;
  });
  onSettingsChanged((next) => controller.updateSettings(next));
}

void main();
