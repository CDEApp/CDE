// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { MIGRATE_DOCS_URL } from "../legacyNotice";
import { LegacyNotice } from "./LegacyNotice";

const openMock = vi.hoisted(() => vi.fn());
vi.mock("@tauri-apps/plugin-shell", () => ({ open: openMock }));

const writeText = vi.fn().mockResolvedValue(undefined);

beforeEach(() => {
  openMock.mockReset().mockResolvedValue(undefined);
  writeText.mockClear();
  Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
});
afterEach(cleanup);

const DIR = "C:\\My Cats";
const A = "C:\\My Cats\\a.cde";
const B = "C:\\My Cats\\b.cde";
const COMMAND = `cde-migrate "${DIR}"`;

describe("LegacyNotice", () => {
  it("shows nothing when there are no legacy files", () => {
    const { container } = render(<LegacyNotice legacy={[]} catalogDir={DIR} />);
    expect(container.firstChild).toBeNull();
  });

  it("names the count and shows the exact command for the catalog folder", () => {
    render(<LegacyNotice legacy={[A, B]} catalogDir={DIR} />);
    expect(screen.getByRole("status").textContent).toContain("2 legacy .cde catalogs not loaded");
    expect(screen.getByText(COMMAND)).toBeTruthy();
  });

  it("Copy puts the command on the clipboard", async () => {
    render(<LegacyNotice legacy={[A]} catalogDir={DIR} />);
    fireEvent.click(screen.getByRole("button", { name: "Copy" }));
    expect(writeText).toHaveBeenCalledWith(COMMAND);
    await waitFor(() => expect(screen.getByRole("button", { name: "Copied" })).toBeTruthy());
  });

  it("Docs opens the migration section in the system browser, not the webview", async () => {
    render(<LegacyNotice legacy={[A]} catalogDir={DIR} />);
    const docs = screen.getByRole("link", { name: "Docs" });
    expect(docs.getAttribute("href")).toBe(MIGRATE_DOCS_URL);
    fireEvent.click(docs);
    await waitFor(() => expect(openMock).toHaveBeenCalledWith(MIGRATE_DOCS_URL));
  });

  it("shows why the link did not open when Tauri refuses it", async () => {
    const win = window as unknown as Record<string, unknown>;
    win.__TAURI_INTERNALS__ = {};
    openMock.mockRejectedValue(new Error("not allowed"));
    try {
      render(<LegacyNotice legacy={[A]} catalogDir={DIR} />);
      fireEvent.click(screen.getByRole("link", { name: "Docs" }));
      await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("not allowed"));
    } finally {
      delete win.__TAURI_INTERNALS__;
    }
  });

  it("Dismiss hides it until the list of legacy files changes", () => {
    const { rerender, container } = render(<LegacyNotice legacy={[A]} catalogDir={DIR} />);
    fireEvent.click(screen.getByRole("button", { name: "Dismiss" }));
    expect(container.firstChild).toBeNull();
    rerender(<LegacyNotice legacy={[A]} catalogDir={DIR} />);
    expect(container.firstChild).toBeNull();
    rerender(<LegacyNotice legacy={[A, B]} catalogDir={DIR} />);
    expect(screen.getByRole("status")).toBeTruthy();
  });
});
