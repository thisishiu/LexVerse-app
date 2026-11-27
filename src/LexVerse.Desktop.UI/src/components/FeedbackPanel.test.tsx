import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { FeedbackPanel } from "./FeedbackPanel";

afterEach(cleanup);

it("asks guests to sign in instead of showing the form", () => {
  render(<FeedbackPanel bridge={{ command: vi.fn() }} signedIn={false} isVietnamese={false} />);
  expect(screen.getByText("Sign in to send feedback from the app.")).toBeInTheDocument();
  expect(screen.queryByRole("button", { name: /Send feedback/ })).not.toBeInTheDocument();
});

it("validates locally, retries with the same key after failure, then resets with a new key", async () => {
  const command = vi.fn().mockRejectedValueOnce(new Error("feedback-timeout")).mockResolvedValue(null);
  render(<FeedbackPanel bridge={{ command }} signedIn isVietnamese={false} />);

  fireEvent.click(screen.getByRole("button", { name: /Send feedback/ }));
  expect(screen.getByRole("alert")).toHaveTextContent("Choose a rating or write at least 3 characters.");
  expect(command).not.toHaveBeenCalled();

  fireEvent.click(screen.getByLabelText("Bug"));
  fireEvent.click(screen.getByRole("button", { name: "2 stars" }));
  expect(screen.getByRole("button", { name: "2 stars" })).toHaveAttribute("aria-pressed", "true");
  fireEvent.change(screen.getByRole("textbox"), { target: { value: "  OCR misses small text  " } });
  fireEvent.click(screen.getByRole("button", { name: /Send feedback/ }));
  await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("Sending timed out"));
  const first = command.mock.calls[0];
  expect(first[0]).toBe("feedback.submit");
  expect(first[1]).toMatchObject({ kind: "bug", rating: 2, message: "OCR misses small text" });
  // The typed values survive the failure.
  expect(screen.getByRole("textbox")).toHaveValue("  OCR misses small text  ");

  fireEvent.click(screen.getByRole("button", { name: /Send feedback/ }));
  await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Thank you!"));
  expect(command.mock.calls[1][1].idempotencyKey).toBe(first[1].idempotencyKey);
  expect(screen.getByRole("textbox")).toHaveValue("");
  expect(screen.getByRole("button", { name: "2 stars" })).toHaveAttribute("aria-pressed", "false");

  fireEvent.click(screen.getByRole("button", { name: "5 stars" }));
  fireEvent.click(screen.getByRole("button", { name: /Send feedback/ }));
  await waitFor(() => expect(command).toHaveBeenCalledTimes(3));
  expect(command.mock.calls[2][1]).toMatchObject({ kind: "idea", rating: 5, message: "" });
  expect(command.mock.calls[2][1].idempotencyKey).not.toBe(first[1].idempotencyKey);
});

it("clicking the selected star clears the rating and Vietnamese copy is used", async () => {
  const command = vi.fn().mockRejectedValue(new Error("feedback-sign-in-required"));
  render(<FeedbackPanel bridge={{ command }} signedIn isVietnamese />);
  fireEvent.click(screen.getByRole("button", { name: "4 sao" }));
  fireEvent.click(screen.getByRole("button", { name: "4 sao" }));
  expect(screen.getByRole("button", { name: "4 sao" })).toHaveAttribute("aria-pressed", "false");
  fireEvent.click(screen.getByRole("button", { name: "3 sao" }));
  fireEvent.click(screen.getByRole("button", { name: /Gửi góp ý/ }));
  await waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent("Hãy đăng nhập lại rồi gửi góp ý."));
});
