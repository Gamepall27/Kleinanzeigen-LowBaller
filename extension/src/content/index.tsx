import type { AnalyzeResult, RequestMessage } from '../shared/messages';
import { loadSettings, onSettingsChanged } from '../shared/settings';
import { ContentController } from './controller';

/** Content script entry point for https://www.kleinanzeigen.de/*. */
async function main(): Promise<void> {
  const settings = await loadSettings();
  const controller = new ContentController(document, settings, (message: RequestMessage) =>
    chrome.runtime.sendMessage<RequestMessage, AnalyzeResult>(message),
  );
  controller.start();
  onSettingsChanged((next) => controller.updateSettings(next));
}

void main();
