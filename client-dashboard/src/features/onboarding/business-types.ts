import type { LucideIcon } from 'lucide-react'
import { Briefcase, GraduationCap, Scissors, Sparkles, Stethoscope } from 'lucide-react'
import { BusinessType } from '@/lib/api/types'

/**
 * The five business types and what each starts with. The services listed are a preview of the API's
 * StarterKit (Slotly.Domain/Tenancy/StarterKit.cs), which is what provisioning actually creates.
 */
export const BUSINESS_TYPES: { value: BusinessType; label: string; examples: string; icon: LucideIcon; starts: string[] }[] = [
  { value: BusinessType.Salon, label: 'Salon or spa', examples: 'Hair, beauty, nails, massage', icon: Scissors, starts: ['Haircut', 'Blow-dry', 'Hair colour', 'Facial', 'Manicure'] },
  { value: BusinessType.Clinic, label: 'Clinic', examples: 'Dental, physio, therapy', icon: Stethoscope, starts: ['Check-up', 'Scale and polish', 'Filling'] },
  { value: BusinessType.Tutor, label: 'Tutor', examples: 'Lessons, coaching, music', icon: GraduationCap, starts: ['Tutoring session'] },
  { value: BusinessType.Consultant, label: 'Consultant', examples: 'Advice, sessions, calls', icon: Briefcase, starts: ['Discovery call', 'Consultation'] },
  { value: BusinessType.Other, label: 'Something else', examples: 'Repairs, rentals, anything', icon: Sparkles, starts: ['Appointment', 'Extended appointment'] },
]
