import { useState, type ReactNode } from 'react'
import { useBlocker } from '@tanstack/react-router'
import { CheckCircle2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { ConfirmDialog } from '@/components/ui/dialog'
import { Alert } from '@/components/ui/feedback'
import { ApiError } from '@/lib/api/client'
import { cn } from '@/lib/cn'

/** A form's working copy next to what is saved, so it knows whether anything is left to save. */
export function useDraft<T>(initial: T) {
  const [saved, setSaved] = useState(initial)
  const [draft, setDraft] = useState(initial)
  return {
    draft,
    saved,
    setDraft,
    patch: (changes: Partial<T>) => setDraft((d) => ({ ...d, ...changes })),
    dirty: JSON.stringify(draft) !== JSON.stringify(saved),
    discard: () => setDraft(saved),
    /** Call after a successful save. */
    commit: (next: T) => {
      setSaved(next)
      setDraft(next)
    },
  }
}

export function errorText(error: unknown): string | null {
  if (!error) return null
  return error instanceof ApiError ? error.userMessage : 'Saving failed. Please try again.'
}

/** Appears when there is something to save, stays in reach while scrolling, and holds the way out. */
export function SaveBar({
  dirty,
  saving,
  justSaved,
  error,
  disabled,
  label = 'Save changes',
  notice,
  className,
  onSave,
  onDiscard,
}: {
  dirty: boolean
  saving: boolean
  justSaved?: boolean
  error?: unknown
  disabled?: boolean
  label?: string
  /** Something to know before saving, kept in view with the button. */
  notice?: ReactNode
  /** Give a width here, not by wrapping: a wrapper as tall as the bar stops it from sticking. */
  className?: string
  onSave: () => void
  onDiscard?: () => void
}) {
  const message = errorText(error)
  if (!dirty) {
    return (
      <p role="status" className="mt-5 flex h-10 items-center gap-1.5 text-13 font-medium text-accent-soft-ink">
        {justSaved && (
          <>
            <CheckCircle2 className="size-4" aria-hidden /> Saved
          </>
        )}
      </p>
    )
  }
  return (
    <div className={cn('sticky bottom-4 z-10 mt-5 rounded-card bg-surface p-4 shadow-hero', className)}>
      {message && (
        <Alert tone="error" className="mb-3">
          {message}
        </Alert>
      )}
      {notice && <div className="mb-3">{notice}</div>}
      <div className="flex items-center gap-2">
        <p className="mr-auto text-13 text-ink-muted">You have unsaved changes.</p>
        {onDiscard && (
          <Button variant="ghost" onClick={onDiscard} disabled={saving}>
            Discard
          </Button>
        )}
        <Button onClick={onSave} loading={saving} disabled={disabled}>
          {label}
        </Button>
      </div>
    </div>
  )
}

/** Asks before leaving a page with unsaved changes, including closing the tab. */
export function UnsavedGuard({ when }: { when: boolean }) {
  const blocker = useBlocker({
    // Same page, other search or hash: nothing is lost.
    shouldBlockFn: ({ current, next }) => when && current.pathname !== next.pathname,
    enableBeforeUnload: () => when,
    withResolver: true,
  })
  if (blocker.status !== 'blocked') return null
  return (
    <ConfirmDialog
      title="Leave without saving?"
      confirmLabel="Leave and lose them"
      cancelLabel="Keep editing"
      onClose={blocker.reset}
      onConfirm={async () => {
        blocker.proceed()
        return false // the blocker unmounts this dialog
      }}
    >
      The changes you made on this page haven't been saved.
    </ConfirmDialog>
  )
}
