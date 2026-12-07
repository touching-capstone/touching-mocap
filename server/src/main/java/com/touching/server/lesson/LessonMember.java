package com.touching.server.lesson;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import java.time.Instant;

/** 수업에 들어온 수강생. 방 코드를 알고 "지금 수업"을 물어본 계정이 여기에 남는다 → 수업 뒤에도 기록을 볼 수 있다 */
@Entity
@Table(name = "lesson_member", uniqueConstraints = @UniqueConstraint(columnNames = {"lessonId", "accountId"}))
public class LessonMember {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false)
    private Long lessonId;

    @Column(nullable = false)
    private Long accountId;

    @Column(nullable = false)
    private Instant joinedAt;

    protected LessonMember() {
    }

    public LessonMember(Long lessonId, Long accountId) {
        this.lessonId = lessonId;
        this.accountId = accountId;
        this.joinedAt = Instant.now();
    }

    public Long getLessonId() { return lessonId; }
    public Long getAccountId() { return accountId; }
}
