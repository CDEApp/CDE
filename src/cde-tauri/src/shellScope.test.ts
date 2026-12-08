import { describe, expect, it } from "vitest";
import { REPO_URL } from "./buildInfo";
import { MIGRATE_DOCS_URL } from "./legacyNotice";
import confText from "../src-tauri/tauri.conf.json?raw";

// The About link is opened through plugin-shell, whose scope is this regex; keep the two in sync.
describe("tauri shell open scope", () => {
  it("allows the repository URL", () => {
    const conf = JSON.parse(confText);
    const pattern: string = conf.plugins.shell.open;
    expect(typeof pattern).toBe("string");
    expect(new RegExp(pattern).test(REPO_URL)).toBe(true);
    expect(new RegExp(pattern).test("https://example.com/")).toBe(false);
  });

  it("allows the migration docs link and no other section", () => {
    const pattern: string = JSON.parse(confText).plugins.shell.open;
    expect(new RegExp(pattern).test(MIGRATE_DOCS_URL)).toBe(true);
    expect(new RegExp(pattern).test(`${REPO_URL}#other`)).toBe(false);
    expect(new RegExp(pattern).test(`${REPO_URL}/issues`)).toBe(false);
  });
});
