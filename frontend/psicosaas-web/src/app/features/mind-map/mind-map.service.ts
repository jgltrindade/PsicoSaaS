import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { MindMapDocument, MindMapEdge, MindMapImage, MindMapMaterial, MindMapNode } from './mind-map.models';

/**
 * Mapa mental do paciente. Conteúdo clínico: só psicólogos vinculados (a API valida) e nunca persistido
 * no navegador nem registrado no console.
 */
@Injectable({ providedIn: 'root' })
export class MindMapService {
  private readonly http = inject(HttpClient);

  get(patientId: string): Observable<MindMapDocument> {
    return this.http.get<MindMapDocument>(`/api/patients/${patientId}/mind-map`);
  }

  save(patientId: string, version: number, nodes: MindMapNode[], edges: MindMapEdge[]): Observable<MindMapDocument> {
    return this.http.put<MindMapDocument>(`/api/patients/${patientId}/mind-map`, { version, nodes, edges });
  }

  material(patientId: string): Observable<MindMapMaterial> {
    return this.http.get<MindMapMaterial>(`/api/patients/${patientId}/mind-map/material`);
  }

  uploadImage(patientId: string, file: File): Observable<MindMapImage> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<MindMapImage>(`/api/patients/${patientId}/mind-map/images`, form);
  }

  /** Imagem descriptografada pela API (o elemento img não envia o Bearer token). */
  downloadImage(imageId: string): Observable<Blob> {
    return this.http.get(`/api/mind-map-images/${imageId}`, { responseType: 'blob' });
  }
}
