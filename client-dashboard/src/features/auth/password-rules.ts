// Mirrors Slotly.Domain.Identity.PasswordPolicy (NIST 800-63B style): length only, no composition
// rules. The API validates again; this just lets the form say so before the round trip.
export const PASSWORD_MIN = 10
export const PASSWORD_MAX = 128

export function passwordProblem(password: string): string | null {
  if (password.length < PASSWORD_MIN) return `Use at least ${PASSWORD_MIN} characters. A short phrase is easy to remember.`
  if (password.length > PASSWORD_MAX) return `Use at most ${PASSWORD_MAX} characters.`
  if (password.trim().length === 0) return 'A password cannot be only spaces.'
  return null
}
