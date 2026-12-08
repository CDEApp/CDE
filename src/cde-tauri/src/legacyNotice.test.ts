import { describe, expect, it } from "vitest";
import { legacyNoticeText, MIGRATE_DOCS_URL, migrateCommand, migrateFolder } from "./legacyNotice";

describe("migrateCommand", () => {
  it("quotes the folder so a path with spaces stays one argument", () => {
    expect(migrateCommand("C:\\My Catalogs")).toBe('cde-migrate "C:\\My Catalogs"');
  });
});

describe("migrateFolder", () => {
  it("is the folder the catalogs were loaded from", () => {
    expect(migrateFolder(["C:\\cats\\sub\\a.cde"], "C:\\cats")).toBe("C:\\cats");
  });

  it("falls back to the folder of the first legacy file, for either separator", () => {
    expect(migrateFolder(["C:\\cats\\a.cde", "C:\\other\\b.cde"], null)).toBe("C:\\cats");
    expect(migrateFolder(["/home/me/cats/a.cde"], null)).toBe("/home/me/cats");
  });

  it("is null with nothing to convert and no folder", () => {
    expect(migrateFolder([], null)).toBeNull();
  });
});

describe("legacyNoticeText", () => {
  it("is null when there are no legacy files", () => {
    expect(legacyNoticeText(0)).toBeNull();
  });

  it("counts the files and agrees in number", () => {
    expect(legacyNoticeText(1)).toBe("1 legacy .cde catalog not loaded. Convert it to .cdex with cde-migrate, then reload:");
    expect(legacyNoticeText(1200)).toContain("1,200 legacy .cde catalogs not loaded. Convert them");
  });
});

describe("MIGRATE_DOCS_URL", () => {
  it("points at the migration section of the repository Readme", () => {
    expect(MIGRATE_DOCS_URL).toBe("https://github.com/CDEApp/CDE#cde-migrate");
  });
});
