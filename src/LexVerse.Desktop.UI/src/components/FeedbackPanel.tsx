import { useRef, useState, type FormEvent } from "react";
import { CheckCircle2, MessageSquareHeart, Send, ShieldCheck, Star } from "lucide-react";
import type { DesktopBridge } from "../bridge";
import { feedbackErrorMessage } from "../feedbackErrors";

export type FeedbackKind = "bug" | "idea" | "praise" | "other";
const kinds: [FeedbackKind, string, string][] = [
  ["bug", "Bug", "Báo lỗi"],
  ["idea", "Idea", "Ý tưởng"],
  ["praise", "Praise", "Khen ngợi"],
  ["other", "Other", "Khác"]
];
const MAX_LENGTH = 2000;

interface FeedbackPanelProps {
  bridge: Pick<DesktopBridge, "command">;
  signedIn: boolean;
  isVietnamese: boolean;
}

/** Sends kind, optional 1–5 rating and text. No translated text, screenshots or window titles. */
export function FeedbackPanel({ bridge, signedIn, isVietnamese }: FeedbackPanelProps) {
  const t = (english: string, vietnamese: string) => isVietnamese ? vietnamese : english;
  const [kind, setKind] = useState<FeedbackKind>("idea");
  const [rating, setRating] = useState<number>();
  const [hover, setHover] = useState<number>();
  const [message, setMessage] = useState("");
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<string>();
  const [sent, setSent] = useState(false);
  // Same key until success, so retrying after a timeout cannot create a duplicate.
  const key = useRef(crypto.randomUUID());

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (sending) return;
    setSent(false);
    if (!rating && message.trim().length < 3) {
      setError("feedback-empty");
      return;
    }
    setSending(true);
    setError(undefined);
    try {
      await bridge.command("feedback.submit", { kind, rating: rating ?? null, message: message.trim(), idempotencyKey: key.current });
      key.current = crypto.randomUUID();
      setSent(true);
      setRating(undefined);
      setMessage("");
      setKind("idea");
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : "feedback-failed");
    } finally {
      setSending(false);
    }
  }

  const shown = hover ?? rating ?? 0;
  const ratingLabels = isVietnamese
    ? ["Rất tệ", "Chưa tốt", "Tạm được", "Tốt", "Tuyệt vời"]
    : ["Poor", "Fair", "Okay", "Good", "Excellent"];
  return (
    <section className="panel feedback-panel" id="feedback" aria-labelledby="feedback-title">
      <header className="panel-heading">
        <div className="panel-heading-copy">
          <div className="panel-icon panel-icon-blue"><MessageSquareHeart size={19} /></div>
          <div>
            <h3 id="feedback-title">{t("Feedback & rating", "Góp ý & đánh giá")}</h3>
            <p className="feedback-subtitle">{t("Tell us what works and what does not. We read every message.", "Cho chúng tôi biết điều gì tốt và điều gì chưa. Mọi góp ý đều được đọc.")}</p>
          </div>
        </div>
      </header>
      {!signedIn ? (
        <p className="feedback-body feedback-note">{t("Sign in to send feedback from the app.", "Đăng nhập để gửi góp ý từ app.")}</p>
      ) : (
        <form onSubmit={(event) => void submit(event)} noValidate>
          <div className="feedback-body">
            <div className="feedback-choices">
              <fieldset className="feedback-field">
                <legend>{t("Type", "Loại góp ý")}</legend>
                <div className="feedback-segments">
                  {kinds.map(([value, english, vietnamese]) => (
                    <label key={value} className={value === kind ? "is-selected" : undefined}>
                      <input type="radio" name="feedback-kind" value={value} checked={value === kind} onChange={() => setKind(value)} />
                      {t(english, vietnamese)}
                    </label>
                  ))}
                </div>
              </fieldset>
              <fieldset className="feedback-field" onMouseLeave={() => setHover(undefined)}>
                <legend>{t("Rating", "Chấm điểm")} <span>{t("optional", "không bắt buộc")}</span></legend>
                <div className="feedback-stars">
                  {[1, 2, 3, 4, 5].map((score) => (
                    <button
                      key={score}
                      type="button"
                      aria-label={t(`${score} star${score > 1 ? "s" : ""}`, `${score} sao`)}
                      aria-pressed={rating === score}
                      className={score <= shown ? "is-on" : undefined}
                      onMouseEnter={() => setHover(score)}
                      onClick={() => setRating(current => current === score ? undefined : score)}
                    >
                      <Star size={20} aria-hidden="true" fill={score <= shown ? "currentColor" : "none"} />
                    </button>
                  ))}
                  <span className="feedback-rating-label" aria-hidden="true">{shown ? ratingLabels[shown - 1] : ""}</span>
                </div>
              </fieldset>
            </div>
            <label className="feedback-field feedback-message">
              <span className="feedback-message-head">
                <span>{t("Message", "Nội dung")}</span>
                <small>{message.length.toLocaleString()}/{MAX_LENGTH.toLocaleString()}</small>
              </span>
              <textarea
                value={message}
                maxLength={MAX_LENGTH}
                rows={4}
                placeholder={t("For a bug, describe what you did and what you expected.", "Với lỗi, hãy ghi bạn đang làm gì và kết quả mong đợi.")}
                onChange={(event) => { setMessage(event.target.value); setSent(false); }}
              />
            </label>
            {error && <p className="feedback-alert" role="alert">{feedbackErrorMessage(error, isVietnamese)}</p>}
            {sent && <p className="feedback-sent" role="status"><CheckCircle2 size={16} aria-hidden="true" /> {t("Thank you! Your feedback was sent.", "Cảm ơn bạn! Góp ý đã được gửi.")}</p>}
          </div>
          <footer className="feedback-footer">
            <p className="feedback-note"><ShieldCheck size={14} aria-hidden="true" /> {t("Only your message, rating and app version are sent. No translated text or screenshots.", "Chỉ gửi nội dung, điểm và phiên bản app. Không gửi văn bản đã dịch hay ảnh chụp màn hình.")}</p>
            <button type="submit" className="button button-primary" disabled={sending}>
              <Send size={15} /> {sending ? t("Sending…", "Đang gửi…") : t("Send feedback", "Gửi góp ý")}
            </button>
          </footer>
        </form>
      )}
    </section>
  );
}
