import { useEffect, useRef } from "react";
import { ShieldCheck } from "lucide-react";

type Props = {
  vietnamese: boolean;
  saving: boolean;
  onEnable: () => void;
  onOpenSettings: () => void;
  onLater: () => void;
};

/** Startup prompt shown while external text processing is off; the native host still asks for the final confirmation. */
export function ConsentPrompt({ vietnamese, saving, onEnable, onOpenSettings, onLater }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const primary = useRef<HTMLButtonElement>(null);
  const t = (en: string, vi: string) => vietnamese ? vi : en;

  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    // showModal focuses the first button; the primary action should start focused.
    primary.current?.focus();
    return () => element?.close();
  }, []);

  return <dialog ref={dialog} className="consent-prompt-dialog" aria-labelledby="consent-prompt-title" aria-describedby="consent-prompt-body"
    onCancel={event => { event.preventDefault(); onLater(); }}
    onKeyDown={event => event.stopPropagation()}>
    <div className="consent-prompt-icon" aria-hidden="true"><ShieldCheck size={22} /></div>
    <h2 id="consent-prompt-title">{t("Turn on translation?", "Bật dịch văn bản?")}</h2>
    <div id="consent-prompt-body">
      <p>{t(
        "External text processing is off, so LexVerse cannot translate yet.",
        "Xử lý văn bản bên ngoài đang tắt nên LexVerse chưa thể dịch.")}</p>
      <p>{t(
        "When it is on, selected, typed and OCR text is sent to the translation service. Performance metrics never include that text. You can turn it off any time in Settings.",
        "Khi bật, văn bản được chọn, nhập và nhận dạng OCR sẽ được gửi tới dịch vụ dịch. Chỉ số hiệu năng không bao giờ chứa nội dung này. Bạn có thể tắt lại bất cứ lúc nào trong Cài đặt.")}</p>
    </div>
    <footer className="button-row">
      <button type="button" className="button button-quiet" disabled={saving} onClick={onLater}>{t("Later", "Để sau")}</button>
      <button type="button" className="button button-secondary" disabled={saving} onClick={onOpenSettings}>{t("Open Settings", "Mở Cài đặt")}</button>
      <button ref={primary} type="button" className="button button-primary" disabled={saving} onClick={onEnable}>
        {saving ? t("Waiting for confirmation…", "Đang chờ xác nhận…") : t("Turn on", "Bật ngay")}
      </button>
    </footer>
  </dialog>;
}
