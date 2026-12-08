const dateTimeFormat = new Intl.DateTimeFormat("hr-HR", {
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  hour12: false,
});

export function formatDateTime(iso: string): string {
  return dateTimeFormat.format(new Date(iso));
}