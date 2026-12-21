import { useState } from 'react'
import { Check, Copy } from 'lucide-react'
import { cn } from '@/lib/cn'

/** A read-only value with a copy button. The result is announced to screen readers. */
export function CopyField({ value, label, className, mono = false }: { value: string; label: string; className?: string; mono?: boolean }) {
  const [copied, setCopied] = useState<'yes' | 'failed' | null>(null)

  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setCopied('yes')
    } catch {
      setCopied('failed')
    }
    window.setTimeout(() => setCopied(null), 2000)
  }

  return (
    <div className={cn('flex items-center gap-2 rounded-control border border-rule bg-surface p-1.5 pl-3.5', className)}>
      <input
        readOnly
        value={value}
        aria-label={label}
        onFocus={(e) => e.currentTarget.select()}
        className={cn('min-w-0 flex-1 bg-transparent text-14 text-ink outline-none', mono && 'font-mono text-13')}
      />
      <button
        type="button"
        onClick={copy}
        className="inline-flex h-8 items-center gap-1.5 rounded-control bg-violet-soft px-3 text-13 font-semibold text-violet-soft-ink hover:brightness-95"
      >
        {copied === 'yes' ? <Check className="size-4" aria-hidden /> : <Copy className="size-4" aria-hidden />}
        {copied === 'yes' ? 'Copied' : 'Copy'}
      </button>
      <span className="sr-only" aria-live="polite">
        {copied === 'yes' ? 'Link copied to clipboard' : copied === 'failed' ? 'Copy failed. Select the text and copy it yourself.' : ''}
      </span>
    </div>
  )
}
