import { cleanup, render, screen } from "@testing-library/react";
import { useState } from "react";
import { I18nextProvider } from "react-i18next";
import { afterEach, expect, it } from "vitest";
import { userEvent } from "vitest/browser";

import { createAppI18n } from "../../shared/i18n/i18n";
import en from "../../shared/i18n/texts/en";
import tr from "../../shared/i18n/texts/tr";
import { CopyFields } from "./components/CopyFields";
import { copyConditions, knownCondition, noCopyDetails } from "./copyDetails";

afterEach(cleanup);

async function show(condition: string, language = "tr") {
  const seen = { condition };
  function Form() {
    const [fields, setFields] = useState({ ...noCopyDetails, condition });
    seen.condition = fields.condition;
    return (
      <CopyFields
        idPrefix="copy"
        fields={fields}
        format="Print"
        onChange={(change) => {
          setFields((current) => ({ ...current, ...change }));
        }}
      />
    );
  }
  render(
    <I18nextProvider
      i18n={await createAppI18n({ storage: { getItem: () => language } })}
    >
      <Form />
    </I18nextProvider>,
  );
  return seen;
}
const list = (name: string) => screen.getByRole("combobox", { name });
const choices = () =>
  [...list("Durum").querySelectorAll("option")].map((item) => item.text);

it("chooses the condition from a list, as the binding", async () => {
  const seen = await show("");
  expect(list("Durum").tagName).toBe("SELECT");
  expect(list("Cilt").tagName).toBe("SELECT");
  expect(choices()).toEqual([
    "Belirtilmedi",
    "Yeni gibi",
    "Çok iyi",
    "İyi",
    "Yıpranmış",
    "Hasarlı",
  ]);
  await userEvent.selectOptions(list("Durum"), "İyi");
  expect(seen.condition).toBe("İyi");
  await userEvent.selectOptions(list("Durum"), "Belirtilmedi");
  expect(seen.condition).toBe("");
});

it("recognizes a condition chosen in the other language and leaves it alone", async () => {
  const seen = await show("As new");
  expect(list("Durum")).toHaveDisplayValue("Yeni gibi");
  expect(choices()).toHaveLength(6);
  expect(seen.condition).toBe("As new");
});

it("keeps words a reader once typed until another condition is chosen", async () => {
  const seen = await show("Kapağı yırtık");
  expect(list("Durum")).toHaveDisplayValue("Kapağı yırtık");
  await userEvent.selectOptions(list("Durum"), "Hasarlı");
  expect(seen.condition).toBe("Hasarlı");
});

it("knows every condition in both languages", () => {
  for (const texts of [en, tr])
    for (const condition of copyConditions)
      expect(knownCondition(texts.copy.conditions[condition])).toBe(condition);
});
