const messages: Record<string, [string, string]> = {
  "feedback-empty": ["Choose a rating or write at least 3 characters.", "Hãy chấm điểm hoặc viết ít nhất 3 ký tự."],
  "feedback-too-long": ["Feedback can be at most 2,000 characters.", "Góp ý tối đa 2.000 ký tự."],
  "feedback-sign-in-required": ["Sign in again, then send your feedback.", "Hãy đăng nhập lại rồi gửi góp ý."],
  "feedback-rate-limited": ["You have sent a lot of feedback recently. Please try again later.", "Bạn đã gửi nhiều góp ý gần đây. Hãy thử lại sau."],
  "feedback-timeout": ["Sending timed out. Check your connection and try again.", "Gửi quá thời gian chờ. Hãy kiểm tra kết nối rồi thử lại."],
  "bridge-timeout": ["Sending timed out. Check your connection and try again.", "Gửi quá thời gian chờ. Hãy kiểm tra kết nối rồi thử lại."],
  "feedback-unavailable": ["Feedback is not available in this build. Use the website instead.", "Bản này chưa hỗ trợ gửi góp ý. Hãy gửi trên website."],
  "feedback-failed": ["Could not send feedback. Please try again.", "Không gửi được góp ý. Vui lòng thử lại."]
};

export function feedbackErrorMessage(code: string, vietnamese: boolean) {
  return (messages[code] ?? messages["feedback-failed"])[vietnamese ? 1 : 0];
}
